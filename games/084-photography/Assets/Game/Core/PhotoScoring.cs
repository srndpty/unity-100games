using System;

namespace Game.Core
{
    public readonly struct PhotoObservation
    {
        public PhotoObservation(int species, int visible, float x, float y, float distance, float facing, bool pose)
        {
            Species = species;
            Visible = visible;
            X = x;
            Y = y;
            Distance = distance;
            Facing = facing;
            Pose = pose;
        }

        public int Species { get; }
        public int Visible { get; }
        public float X { get; }
        public float Y { get; }
        public float Distance { get; }
        public float Facing { get; }
        public bool Pose { get; }
    }

    public readonly struct PhotoScore
    {
        internal PhotoScore(int composition, int distance, int facing, int pose)
        {
            Composition = composition;
            Distance = distance;
            Facing = facing;
            Pose = pose;
        }

        public int Composition { get; }
        public int Distance { get; }
        public int Facing { get; }
        public int Pose { get; }
        public int Total => Composition + Distance + Facing + Pose;
    }

    public static class PhotoScoring
    {
        public const int SampleCount = 5;

        public static PhotoScore? Evaluate(PhotoObservation observation, float near, float ideal, float far)
        {
            if (observation.Species < 0 || observation.Species >= PhotoAlbum.SpeciesCount
                || observation.Visible < 1 || observation.Visible > SampleCount
                || !InRange(observation.X, 0, 1) || !InRange(observation.Y, 0, 1)
                || !InRange(observation.Distance, 0, float.MaxValue) || !InRange(observation.Facing, -1, 1)
                || !ValidDistances(near, ideal, far))
            {
                return null;
            }

            var x = observation.X - 0.5f;
            var y = observation.Y - 0.5f;
            var center = 1f - MathF.Sqrt(2f * (x * x + y * y));
            var distance = observation.Distance <= ideal
                ? (observation.Distance - near) / (ideal - near)
                : (far - observation.Distance) / (far - ideal);
            return new PhotoScore(
                Points(center * observation.Visible / SampleCount),
                Points(distance),
                Points((observation.Facing + 1f) * 0.5f),
                observation.Pose ? 25 : 10);
        }

        public static bool ValidDistances(float near, float ideal, float far)
            => float.IsFinite(far) && near >= 0 && near < ideal && ideal < far;

        private static bool InRange(float value, float min, float max) => value >= min && value <= max;

        private static int Points(float fraction) => (int)MathF.Floor(25f * Math.Clamp(fraction, 0f, 1f) + 0.5f);
    }
}
