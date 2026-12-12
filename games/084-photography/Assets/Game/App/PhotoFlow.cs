using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum PhotoScreen
    {
        Title, Course, Paused, Selection, Result
    }

    public sealed class PhotoFlow
    {
        public const int TickRate = 60;
        private readonly int _courseTicks;
        private double _fraction;

        public PhotoFlow(int courseTicks)
        {
            if (courseTicks < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(courseTicks));
            }

            _courseTicks = courseTicks;
        }

        public PhotoScreen Screen { get; private set; }
        public PhotoAlbum Album { get; private set; } = new();
        public int Tick { get; private set; }
        public bool LastTick => Tick == _courseTicks;

        public bool StartOrResume()
        {
            if (Screen == PhotoScreen.Paused)
            {
                Screen = PhotoScreen.Course;
                return true;
            }

            if (Screen != PhotoScreen.Title && Screen != PhotoScreen.Result)
            {
                return false;
            }

            Reset();
            Screen = PhotoScreen.Course;
            return true;
        }

        public void Pause()
        {
            if (Screen == PhotoScreen.Course)
            {
                _fraction = 0;
                Screen = PhotoScreen.Paused;
            }
        }

        public void ReturnToTitle()
        {
            Reset();
            Screen = PhotoScreen.Title;
        }

        public void Advance(double seconds, Action onTick)
        {
            if (Screen != PhotoScreen.Course || !double.IsFinite(seconds) || seconds <= 0)
            {
                return;
            }

            _fraction += Math.Min(seconds * TickRate, 8);
            var steps = (int)_fraction;
            _fraction -= steps;
            for (var i = 0; i < steps && Screen == PhotoScreen.Course; i++)
            {
                Step(onTick);
            }
        }

        public void Step(Action onTick)
        {
            if (Screen != PhotoScreen.Course)
            {
                return;
            }

            Tick++;
            onTick();
            if (LastTick)
            {
                Album.BeginSelection();
                Screen = PhotoScreen.Selection;
            }
        }

        public PhotoAlbum.Exposure? PrepareExposure(IReadOnlyList<PhotoScore?> scores)
            => Screen == PhotoScreen.Course ? Album.Prepare(scores) : null;

        public bool CommitExposure(PhotoAlbum.Exposure exposure)
            => Screen == PhotoScreen.Course && Album.Commit(exposure);

        public bool Select(int species, int? id) => Screen == PhotoScreen.Selection && Album.Select(species, id);

        public void Submit()
        {
            if (Screen == PhotoScreen.Selection)
            {
                Album.Submit();
                Screen = PhotoScreen.Result;
            }
        }

        private void Reset()
        {
            Tick = 0;
            _fraction = 0;
            Album = new PhotoAlbum();
        }
    }
}
