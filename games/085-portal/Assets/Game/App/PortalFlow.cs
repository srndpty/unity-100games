namespace Game.App
{
    public enum PortalScreen { Title, RoomIntro, Playing, RoomClear, Paused, Result }

    public sealed class PortalFlow
    {
        public const int RoomCount = 5;
        public const float TickSeconds = 1f / 60;
        public const int IntroTicks = 60;
        public const int ClearTicks = 90;
        private PortalScreen _resumeScreen;
        private int _transitionTicks;
        private double _tickTotal;
        private double _roundOff;
        private long _issuedTicks;

        public PortalScreen Screen { get; private set; }
        public int Room { get; private set; }
        public double DroppedTickTime { get; private set; }
        public bool IsActive => Screen is PortalScreen.RoomIntro or PortalScreen.Playing or PortalScreen.RoomClear;

        public bool Start()
        {
            if (Screen != PortalScreen.Title && Screen != PortalScreen.Result)
            {
                return false;
            }

            Room = 0;
            DroppedTickTime = 0;
            Screen = PortalScreen.RoomIntro;
            _transitionTicks = IntroTicks;
            ResetClock();
            return true;
        }

        public bool ClearRoom()
        {
            if (Screen != PortalScreen.Playing)
            {
                return false;
            }

            Screen = PortalScreen.RoomClear;
            _transitionTicks = ClearTicks;
            ResetClock();
            return true;
        }

        public void StepTransition()
        {
            if (Screen is not (PortalScreen.RoomIntro or PortalScreen.RoomClear) || --_transitionTicks > 0)
            {
                return;
            }

            if (Screen == PortalScreen.RoomIntro)
            {
                Screen = PortalScreen.Playing;
            }
            else if (Room == RoomCount - 1)
            {
                Screen = PortalScreen.Result;
            }
            else
            {
                Room++;
                Screen = PortalScreen.RoomIntro;
                _transitionTicks = IntroTicks;
            }

            ResetClock();
        }

        public void Pause()
        {
            if (IsActive)
            {
                _resumeScreen = Screen;
                Screen = PortalScreen.Paused;
                ResetClock();
            }
        }

        public void Resume()
        {
            if (Screen == PortalScreen.Paused)
            {
                Screen = _resumeScreen;
                ResetClock();
            }
        }

        public bool ReturnToTitle()
        {
            if (Screen is not (PortalScreen.Paused or PortalScreen.Result))
            {
                return false;
            }

            Screen = PortalScreen.Title;
            Room = 0;
            DroppedTickTime = 0;
            _resumeScreen = PortalScreen.Title;
            _transitionTicks = 0;
            ResetClock();
            return true;
        }

        public void ResetClock()
        {
            _tickTotal = 0;
            _roundOff = 0;
            _issuedTicks = 0;
        }

        public int Advance(double seconds)
        {
            if (!IsActive || !(seconds > 0) || double.IsInfinity(seconds))
            {
                return 0;
            }

            // Add the capped time with compensation before splitting off whole ticks.
            var requested = seconds * 60;
            var accepted = System.Math.Min(requested, 6);
            DroppedTickTime = System.Math.Min(double.MaxValue, DroppedTickTime + requested - accepted);
            var adjusted = accepted - _roundOff;
            var total = _tickTotal + adjusted;
            _roundOff = (total - _tickTotal) - adjusted;
            _tickTotal = total;
            var whole = (long)total;
            var due = (int)(whole - _issuedTicks);
            _issuedTicks = whole;
            return due;
        }
    }
}
