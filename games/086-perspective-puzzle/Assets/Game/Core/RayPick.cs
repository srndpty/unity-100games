namespace Game.Core
{
    /// <summary>視線（e + D·s/One）と直方体のスラブ法。距離 s を有理数 num/den（den &gt; 0）で返す。</summary>
    public static class RayPick
    {
        /// <summary>
        /// 視線が距離 [0, <paramref name="reach"/>] で閉じた直方体に入るか。入るなら入った距離（中にいれば 0）。
        /// </summary>
        public static bool Enter(Vec3i eye, Vec3i direction, Box3i box, long reach, out long num, out long den)
        {
            long lowNum = 0;
            long lowDen = 1;
            var highNum = reach;
            long highDen = 1;
            for (var axis = 0; axis < 3; axis++)
            {
                long d = direction[axis];
                long e = eye[axis];
                long min = box.Min[axis];
                long max = box.Max[axis];
                if (d == 0)
                {
                    if (e < min || e > max)
                    {
                        num = 0;
                        den = 1;
                        return false;
                    }

                    continue;
                }

                // s = (面 − e)·One / d
                long near;
                long far;
                long div;
                if (d > 0)
                {
                    near = (min - e) * ViewAngle.One;
                    far = (max - e) * ViewAngle.One;
                    div = d;
                }
                else
                {
                    near = (e - max) * ViewAngle.One;
                    far = (e - min) * ViewAngle.One;
                    div = -d;
                }

                if (near * lowDen > lowNum * div)
                {
                    lowNum = near;
                    lowDen = div;
                }

                if (far * highDen < highNum * div)
                {
                    highNum = far;
                    highDen = div;
                }
            }

            num = lowNum;
            den = lowDen;
            return lowNum * highDen <= highNum * lowDen;
        }
    }
}
