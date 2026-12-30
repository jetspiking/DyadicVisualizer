using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Bitwave.Audio;
using Bitwave.Visual;

namespace Bitwave
{
    public sealed partial class MainWindow : Window
    {
        private static readonly String[] SongPatterns = { "*.mp3", "*.m4a", "*.aac", "*.flac", "*.wav", "*.wma", "*.mp4" };
        private static readonly Geometry PlayShape = Geometry.Parse("M 2,0 L 14,8 L 2,16 Z");
        private static readonly Geometry PauseShape = Geometry.Parse("M 1,0 H 5.5 V 16 H 1 Z M 10.5,0 H 15 V 16 H 10.5 Z");

        private static readonly Geometry CopyShape = Geometry.Parse("F0 M 5,1 H 14 V 12 H 5 Z M 6.4,2.4 V 10.6 H 12.6 V 2.4 Z M 2,4 H 3.4 V 13.6 H 11 V 15 H 2 Z");
        private static readonly Geometry DoneShape = Geometry.Parse("M 1.6,8.7 L 6,13 L 14.6,3.6 L 13.5,2.6 L 5.9,10.9 L 2.6,7.6 Z");

        private readonly AudioEngine _engine;
        private readonly DispatcherTimer _outputTimer;
        private Boolean _seeking;
        private Boolean _updating;
        private Boolean? _shownPlaying;
        private Boolean _closed;
        private DateTime _lastPointerMove;
        private DateTime _noteUntil;
        private DateTime _seekShownUntil;
        private Int32 _toneExponent;
        private readonly Button[] _partButtons;
        private EndlessTrack? _endless;
        private NowPlaying? _shownSong;
        private Int32 _shownPart = -1;
        private Int64 _series;
        private Int64 _index;
        private String _name = "";
        private String _boxText = "";
        private SongRules _rules = SongRules.Plain;
        private Int32 _asked;

        public MainWindow()
        {
            InitializeComponent();
            _toneExponent = 8;
            _lastPointerMove = DateTime.UtcNow;
            _partButtons = new Button[] { BuildUpButton, MainButton, VariationButton, EndingButton };
            _series = NewSeries();
            _endless = new EndlessTrack(_series, 0, LengthSlider.Value * 60.0);
            _engine = new AudioEngine(_endless);
            _engine.EnsureOutput();
            Stage.Attach(_engine);

            PlayButton.Click += new EventHandler<RoutedEventArgs>(OnPlayClick);
            PreviousButton.Click += new EventHandler<RoutedEventArgs>(OnPreviousClick);
            NextButton.Click += new EventHandler<RoutedEventArgs>(OnNextClick);
            foreach (Button button in _partButtons)
            {
                button.Click += new EventHandler<RoutedEventArgs>(OnPartClick);
            }

            AutoSwitch.IsCheckedChanged += new EventHandler<RoutedEventArgs>(OnAutoChanged);
            LengthSlider.ValueChanged += new EventHandler<RangeBaseValueChangedEventArgs>(OnLengthChanged);
            CopyIcon.Data = CopyShape;
            CopyButton.Click += new EventHandler<RoutedEventArgs>(OnCopyClick);
            SeriesBox.KeyDown += new EventHandler<KeyEventArgs>(OnSeriesKey);
            SeriesBox.LostFocus += new EventHandler<FocusChangedEventArgs>(OnSeriesLeft);
            SeriesBox.CopyingToClipboard += new EventHandler<RoutedEventArgs>(OnSeriesCopy);
            SeriesBox.PastingFromClipboard += new EventHandler<RoutedEventArgs>(OnSeriesPaste);
            NewSeriesButton.Click += new EventHandler<RoutedEventArgs>(OnNewSeriesClick);
            ShowRules();
            foreach (TextBox box in new TextBox[] { FormulaBox, InnerBox })
            {
                box.KeyDown += new EventHandler<KeyEventArgs>(OnFormulaKey);
                box.LostFocus += new EventHandler<FocusChangedEventArgs>(OnFormulaLeft);
            }

            FormulaExamples.Flyout = ExamplesFor(FormulaBox);
            InnerExamples.Flyout = ExamplesFor(InnerBox);
            EndlessItem.Click += new EventHandler<RoutedEventArgs>(OnEndlessClick);
            OpenItem.Click += new EventHandler<RoutedEventArgs>(OnOpenClick);
            SeekSlider.AddHandler(PointerPressedEvent, new EventHandler<PointerPressedEventArgs>(OnSeekPressed), RoutingStrategies.Tunnel);
            SeekSlider.AddHandler(PointerReleasedEvent, new EventHandler<PointerReleasedEventArgs>(OnSeekReleased), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
            SeekSlider.ValueChanged += new EventHandler<RangeBaseValueChangedEventArgs>(OnSeekChanged);
            VolumeSlider.ValueChanged += new EventHandler<RangeBaseValueChangedEventArgs>(OnVolumeChanged);
            TonesSlider.ValueChanged += new EventHandler<RangeBaseValueChangedEventArgs>(OnTonesChanged);
            AddHandler(DragDrop.DropEvent, new EventHandler<DragEventArgs>(OnDrop));
            AddHandler(KeyDownEvent, new EventHandler<KeyEventArgs>(OnShortcut), RoutingStrategies.Tunnel);
            AddHandler(PointerMovedEvent, new EventHandler<PointerEventArgs>(OnAnyPointerMoved), RoutingStrategies.Tunnel, true);
            Closed += new EventHandler(OnClosed);

            _outputTimer = new DispatcherTimer(TimeSpan.FromSeconds(1.0), DispatcherPriority.Background, new EventHandler(OnOutputTimer));
            _outputTimer.Start();
            ShowSource(_engine.Source);
            ShowPlaying(false);
            RequestAnimationFrame(new Action<TimeSpan>(OnFrame));
        }

        private void OnFrame(TimeSpan time)
        {
            if (_closed)
            {
                return;
            }

            Boolean playing = _engine.IsPlaying;
            if (_shownPlaying != playing)
            {
                ShowPlaying(playing);
            }

            ShowSong();
            if (!_seeking && DateTime.UtcNow > _seekShownUntil)
            {
                _updating = true;
                SeekSlider.Value = Stage.HeardPosition;
                _updating = false;
            }

            ElapsedText.Text = FormatTime(SeekSlider.Value);
            Boolean hideBar = WindowState == WindowState.FullScreen && playing && DateTime.UtcNow - _lastPointerMove > TimeSpan.FromSeconds(2.5);
            Bar.IsVisible = !hideBar;
            Root.Cursor = hideBar ? new Cursor(StandardCursorType.None) : Cursor.Default;
            String? error = _engine.Error;
            if (error != null)
            {
                Stage.Note = error;
            }
            else if (DateTime.UtcNow > _noteUntil)
            {
                Stage.Note = "";
            }

            Stage.InvalidateVisual();
            RequestAnimationFrame(new Action<TimeSpan>(OnFrame));
        }

        private void OnOutputTimer(Object? sender, EventArgs e)
        {
            _engine.EnsureOutput();
        }

        private void ShowPlaying(Boolean playing)
        {
            _shownPlaying = playing;
            PlayIcon.Data = playing ? PauseShape : PlayShape;
            AutomationProperties.SetName(PlayButton, playing ? "Pause" : "Play");
        }

        /// <summary>Follows the song that is heard, which can end and make place for the next one at any moment.</summary>
        private void ShowSong()
        {
            NowPlaying song = Stage.Heard ?? _engine.Source.Now;
            if (!ReferenceEquals(song, _shownSong))
            {
                _shownSong = song;
                _shownPart = -1;
                _updating = true;
                SeekSlider.Maximum = Math.Max(1.0, song.Duration);
                _updating = false;
                TotalText.Text = FormatTime(song.Duration);
                Title = song.Title + " - Dyadic Visualizer";
                _name = song.Name ?? _name;
                if (!SeriesBox.IsKeyboardFocusWithin)
                {
                    ShowName();
                }
            }

            Int32 part = song.PartAt(Stage.HeardPosition);
            if (part < 0 || part == _shownPart)
            {
                return;
            }

            _shownPart = part;
            Int32 on = (Int32)song.Parts[part].Stage;
            Int32 coming = part + 1 < song.Parts.Length ? (Int32)song.Parts[part + 1].Stage : on;
            for (Int32 i = 0; i < _partButtons.Length; i++)
            {
                _partButtons[i].Classes.Set("on", i == on);
                _partButtons[i].Classes.Set("coming", i == coming && i != on);
            }
        }

        private void ShowSource(ISoundSource source)
        {
            _updating = true;
            SeekSlider.Value = 0.0;
            _updating = false;
            SongFile? song = source as SongFile;
            _endless = source as EndlessTrack;
            TonesPanel.IsVisible = song != null;
            PartsPanel.IsVisible = _endless != null;
            SettingsButton.IsVisible = _endless != null;
            PreviousButton.IsVisible = _endless != null;
            NextButton.IsVisible = _endless != null;
            if (song != null)
            {
                TonesSlider.Value = song.ToneExponent;
                ShowTones();
            }
        }

        private void ShowTones()
        {
            TonesText.Text = String.Format(CultureInfo.InvariantCulture, _toneExponent == 0 ? "{0} tone" : "{0} tones", 1 << _toneExponent);
        }

        private void OnPlayClick(Object? sender, RoutedEventArgs e)
        {
            _engine.IsPlaying = !_engine.IsPlaying;
        }

        private static Int32 NewSeries()
        {
            return Random.Shared.Next(1, 100000);
        }

        private void OnEndlessClick(Object? sender, RoutedEventArgs e)
        {
            PlayEndless(true);
        }

        private void PlayEndless(Boolean play)
        {
            PlayEndless(new EndlessTrack(_series, _index, LengthSlider.Value * 60.0, _rules), play);
        }

        private void PlayEndless(EndlessTrack track, Boolean play)
        {
            track.Stay = AutoSwitch.IsChecked == false;
            _engine.SetSource(track, play);
            ShowSource(track);
        }

        /// <summary>Back to the start of the song, or to the one before when it only just started.</summary>
        private void OnPreviousClick(Object? sender, RoutedEventArgs e)
        {
            if (Stage.HeardPosition > 3.0)
            {
                SeekTo(0.0);
            }
            else
            {
                _engine.Skip(-1);
            }
        }

        private void OnNextClick(Object? sender, RoutedEventArgs e)
        {
            _engine.Skip(1);
        }

        private void OnPartClick(Object? sender, RoutedEventArgs e)
        {
            Push(Array.IndexOf(_partButtons, sender));
        }

        /// <summary>The button lights up as the next part once the music has been written up to there.</summary>
        private void Push(Int32 part)
        {
            _endless?.Push((Stage)part);
        }

        private void OnAutoChanged(Object? sender, RoutedEventArgs e)
        {
            if (_endless != null)
            {
                _endless.Stay = AutoSwitch.IsChecked == false;
            }
        }

        private void OnLengthChanged(Object? sender, RangeBaseValueChangedEventArgs e)
        {
            LengthText.Text = FormatTime(e.NewValue * 60.0);
            if (_endless != null)
            {
                _endless.LengthSeconds = e.NewValue * 60.0;
            }
        }

        private void OnNewSeriesClick(Object? sender, RoutedEventArgs e)
        {
            _series = NewSeries();
            _index = 0;
            _asked++;
            PlayEndless(_engine.IsPlaying);
        }

        /// <summary>The song that is heard, without the formulas because those are in boxes of their own.</summary>
        private void ShowName()
        {
            _boxText = _name.Split(';')[0];
            SeriesBox.Text = _boxText;
            SeriesText.Text = "";
        }

        private async void OnCopyClick(Object? sender, RoutedEventArgs e)
        {
            await CopyName();
            CopyIcon.Data = DoneShape;
            await Task.Delay(1500);
            CopyIcon.Data = CopyShape;
        }

        private Task CopyName()
        {
            return Clipboard?.SetTextAsync(_name) ?? Task.CompletedTask;
        }

        /// <summary>Whoever copies all of the box gets the formulas as well, when they are not the usual ones.</summary>
        private async void OnSeriesCopy(Object? sender, RoutedEventArgs e)
        {
            if (SeriesBox.Text == _boxText && SeriesBox.SelectedText == _boxText && _boxText == _name.Split(';')[0])
            {
                e.Handled = true;
                await CopyName();
            }
        }

        private async void OnSeriesPaste(Object? sender, RoutedEventArgs e)
        {
            if (Clipboard == null || SeriesBox.SelectedText != (SeriesBox.Text ?? ""))
            {
                return;
            }

            e.Handled = true;
            String? text = await Clipboard.TryGetTextAsync();
            if (text != null)
            {
                TakeName(text, true);
            }
        }

        private void OnSeriesKey(Object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                TakeName(SeriesBox.Text ?? "", false);
                e.Handled = true;
            }
        }

        private void OnSeriesLeft(Object? sender, FocusChangedEventArgs e)
        {
            if (SeriesBox.Text == _boxText)
            {
                ShowName();
            }
            else
            {
                TakeName(SeriesBox.Text ?? "", false);
            }
        }

        /// <summary>A whole text without formulas means those of z^2 + c. Otherwise they stay as they are.</summary>
        private void TakeName(String text, Boolean whole)
        {
            SongName? name = SongName.Read(text);
            if (name == null)
            {
                ShowName();
                SeriesText.Text = "Not a number or a date and time";
                return;
            }

            _boxText = SongName.Show(name.Series, name.Index);
            SeriesBox.Text = _boxText;
            Boolean keep = !whole && name.Formula == null;
            Take(name.Series, name.Index, keep ? SongRules.Show(_rules.Set) : name.Formula ?? "", keep ? SongRules.Show(_rules.Inner.Set) : name.Inner ?? "");
        }

        private MenuFlyout ExamplesFor(TextBox box)
        {
            MenuFlyout menu = new MenuFlyout();
            menu.Placement = PlacementMode.BottomEdgeAlignedRight;
            foreach (String example in SongRules.Examples)
            {
                MenuItem item = new MenuItem();
                item.Header = example;
                item.Click += new EventHandler<RoutedEventArgs>((Object? sender, RoutedEventArgs e) =>
                {
                    box.Text = example;
                    TakeFormulas();
                });
                menu.Items.Add(item);
            }

            return menu;
        }

        private void OnFormulaKey(Object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                TakeFormulas();
                e.Handled = true;
            }
        }

        private void OnFormulaLeft(Object? sender, FocusChangedEventArgs e)
        {
            TakeFormulas();
        }

        private void ShowRules()
        {
            FormulaBox.Text = SongRules.Show(_rules.Set);
            InnerBox.Text = SongRules.Show(_rules.Inner.Set);
            FormulaText.Text = "";
        }

        /// <summary>Starts a song from the formulas that were typed. It takes a moment to find out what a new set looks like.</summary>
        private void TakeFormulas()
        {
            String formula = FormulaBox.Text ?? "";
            String inner = InnerBox.Text ?? "";
            if (formula == SongRules.Show(_rules.Set) && inner == SongRules.Show(_rules.Inner.Set))
            {
                return;
            }

            Take(_series, _index, formula, inner);
        }

        private async void Take(Int64 series, Int64 index, String formula, String inner)
        {
            Int32 asked = ++_asked;
            Double length = LengthSlider.Value * 60.0;
            try
            {
                SongRules rules = await Task.Run(new Func<SongRules>(() => SongRules.Read(formula, inner)));
                EndlessTrack track = await Task.Run(new Func<EndlessTrack>(() => new EndlessTrack(series, index, length, rules)));
                if (asked == _asked && !_closed)
                {
                    _series = series;
                    _index = index;
                    _rules = rules;
                    ShowRules();
                    PlayEndless(track, _engine.IsPlaying);
                }
            }
            catch (FormulaException problem)
            {
                if (asked == _asked)
                {
                    FormulaText.Text = problem.Message;
                    ShowName();
                }
            }
        }

        private async void OnOpenClick(Object? sender, RoutedEventArgs e)
        {
            FilePickerFileType songs = new FilePickerFileType("Songs");
            songs.Patterns = SongPatterns;
            FilePickerOpenOptions options = new FilePickerOpenOptions();
            options.Title = "Open a song";
            options.AllowMultiple = false;
            options.FileTypeFilter = new FilePickerFileType[] { songs };
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(options);
            if (files.Count > 0)
            {
                await OpenSong(files[0].TryGetLocalPath());
            }
        }

        private async void OnDrop(Object? sender, DragEventArgs e)
        {
            IStorageItem? item = e.DataTransfer.TryGetFiles()?.FirstOrDefault();
            if (item != null)
            {
                await OpenSong(item.TryGetLocalPath());
            }
        }

        public async Task OpenSong(String? path)
        {
            if (path == null)
            {
                return;
            }

            try
            {
                Int32 exponent = _toneExponent;
                SongFile song = await Task.Run(new Func<SongFile>(() => new SongFile(path)));
                song.ToneExponent = exponent;
                _engine.SetSource(song, true);
                ShowSource(song);
            }
            catch (Exception ex)
            {
                Stage.Note = "Could not open " + Path.GetFileName(path) + ": " + ex.Message;
                _noteUntil = DateTime.UtcNow.AddSeconds(8.0);
            }
        }

        private void OnSeekPressed(Object? sender, PointerPressedEventArgs e)
        {
            _seeking = true;
        }

        private void OnSeekReleased(Object? sender, PointerReleasedEventArgs e)
        {
            if (_seeking)
            {
                SeekTo(SeekSlider.Value);
                _seeking = false;
            }
        }

        private void OnSeekChanged(Object? sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_updating && !_seeking)
            {
                SeekTo(e.NewValue);
            }
        }

        /// <summary>Keeps the slider where it was put until the new position reaches the speakers.</summary>
        private void SeekTo(Double seconds)
        {
            _seekShownUntil = DateTime.UtcNow.AddSeconds(0.25);
            _engine.Seek(seconds);
        }

        private void OnVolumeChanged(Object? sender, RangeBaseValueChangedEventArgs e)
        {
            _engine.Volume = (Single)e.NewValue;
        }

        private void OnTonesChanged(Object? sender, RangeBaseValueChangedEventArgs e)
        {
            _toneExponent = (Int32)Math.Round(e.NewValue);
            if (_engine.Source is SongFile song)
            {
                song.ToneExponent = _toneExponent;
            }

            ShowTones();
        }

        private void OnShortcut(Object? sender, KeyEventArgs e)
        {
            if (e.Source is TextBox)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.D1 or Key.D2 or Key.D3 or Key.D4 when _endless != null:
                    Push(e.Key - Key.D1);
                    e.Handled = true;
                    break;
                case Key.A when _endless != null:
                    AutoSwitch.IsChecked = AutoSwitch.IsChecked == false;
                    e.Handled = true;
                    break;
                case Key.N when _endless != null:
                    OnNextClick(sender, e);
                    e.Handled = true;
                    break;
                case Key.P when _endless != null:
                    OnPreviousClick(sender, e);
                    e.Handled = true;
                    break;
                case Key.Space:
                    _engine.IsPlaying = !_engine.IsPlaying;
                    e.Handled = true;
                    break;
                case Key.F11:
                    WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
                    e.Handled = true;
                    break;
                case Key.Escape:
                    if (WindowState == WindowState.FullScreen)
                    {
                        WindowState = WindowState.Normal;
                        e.Handled = true;
                    }

                    break;
            }
        }

        private void OnAnyPointerMoved(Object? sender, PointerEventArgs e)
        {
            _lastPointerMove = DateTime.UtcNow;
        }

        private void OnClosed(Object? sender, EventArgs e)
        {
            _closed = true;
            _outputTimer.Stop();
            _engine.Dispose();
        }

        private static String FormatTime(Double seconds)
        {
            Int32 whole = (Int32)Math.Max(0.0, seconds);
            return String.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", whole / 60, whole % 60);
        }
    }
}
