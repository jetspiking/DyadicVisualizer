using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Bitwave.Audio
{
    /// <summary>
    /// Something that takes a while and is needed later. Another thread works it out in the meantime. In a browser there
    /// is only one thread, so there it waits in line for quiet moments, and does one step in each of them. The last thing
    /// the steps give is the value.
    /// </summary>
    public sealed class Ahead<T>
    {
        private readonly Lock _gate = new Lock();
        private IEnumerator<T>? _steps;
        private T? _value;

        public Ahead(IEnumerable<T> steps, Boolean planned = true)
        {
            _steps = steps.GetEnumerator();
            if (planned)
            {
                Ahead.Plan(new Func<Boolean>(Step));
            }
        }

        public Boolean Ready
        {
            get
            {
                lock (_gate)
                {
                    return _steps == null;
                }
            }
        }

        /// <summary>Does what is left first, if it is needed earlier than expected.</summary>
        public T Value
        {
            get
            {
                while (Step())
                {
                }

                return _value!;
            }
        }

        /// <summary>Does the next step. Says whether there was any.</summary>
        public Boolean Step()
        {
            lock (_gate)
            {
                if (_steps == null)
                {
                    return false;
                }

                if (_steps.MoveNext())
                {
                    _value = _steps.Current;
                    return true;
                }

                _steps.Dispose();
                _steps = null;
                return false;
            }
        }
    }

    public static class Ahead
    {
        private static readonly Queue<Func<Boolean>> Line = new Queue<Func<Boolean>>();

        /// <summary>Work in steps: it is called until it says that nothing is left.</summary>
        public static void Plan(Func<Boolean> work)
        {
            if (OperatingSystem.IsBrowser())
            {
                Line.Enqueue(work);
                return;
            }

            Task.Run(new Action(() =>
            {
                while (work())
                {
                }
            }));
        }

        /// <summary>Does one step of the first thing in line, for a browser with a moment to spare. Says whether there was any.</summary>
        public static Boolean Work()
        {
            if (!Line.TryPeek(out Func<Boolean>? work))
            {
                return false;
            }

            if (!work())
            {
                Line.Dequeue();
            }

            return true;
        }
    }
}
