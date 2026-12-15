using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// 完了判定「重力の向きを変えても操作が一貫している」：部屋を 90 度ずつ回し、始めの重力も回すと、
    /// 同じ（ローカルの）入力の列で軌跡も回した形になる。全ての Tick で照合する。
    /// </summary>
    public sealed class SymmetryTests
    {
        [Test]
        public void RotatedRoomsReplayTheSameMotion()
        {
            var compared = 0;
            for (uint seed = 1; seed <= 60; seed++)
            {
                var rng = new Lab.Rng(seed * 7919);
                var map = Lab.RandomMap(rng, 10);
                var start = (Gravity)rng.Next(4);
                var inputs = new List<PlayerInput>();
                for (var t = 0; t < 500; t++) { inputs.Add(Lab.RandomInput(rng)); }

                var runs = new GravityRun[4];
                var maps = map;
                for (var k = 0; k < 4; k++)
                {
                    runs[k] = Lab.Run(maps, GravityFrame.Rotate(start, k));
                    maps = Lab.RotateMap(maps);
                }

                var extent = runs[0].Room.Extent;
                foreach (var input in inputs)
                {
                    foreach (var run in runs) { run.Tick(input); }
                    var body = runs[0].Player.Body;
                    for (var k = 1; k < 4; k++)
                    {
                        body = GravityFrame.RotateInSquare(body, extent);
                        var other = runs[k];
                        Assert.That(other.Player.Body, Is.EqualTo(body), $"シード {seed} 回転 {k}");
                        Assert.That(other.Player.Gravity, Is.EqualTo(GravityFrame.Rotate(runs[0].Player.Gravity, k)));
                        Assert.That(other.Player.VelocityRight, Is.EqualTo(runs[0].Player.VelocityRight));
                        Assert.That(other.Player.VelocityUp, Is.EqualTo(runs[0].Player.VelocityUp));
                        Assert.That(other.Status, Is.EqualTo(runs[0].Status));
                        Assert.That(other.Turns, Is.EqualTo(runs[0].Turns));
                        compared++;
                    }
                }
            }

            Assert.That(compared, Is.EqualTo(60 * 500 * 3));
        }

        [Test]
        public void RotatedMapKeepsTheRoomValid()
        {
            var map = Lab.Box10;
            for (var k = 0; k < 4; k++)
            {
                var room = Lab.Room(map, GravityFrame.Rotate(Gravity.Down, k));
                Assert.That(room.Size, Is.EqualTo(10));
                map = Lab.RotateMap(map);
            }

            Assert.That(map, Is.EqualTo(Lab.Box10), "4 回回すと元に戻る");
        }
    }
}
