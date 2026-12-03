using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>ある Tick の終わりの個体数（植物は草の総量と草のあるマスの数）。</summary>
    public readonly struct Sample
    {
        public Sample(long tick, int herbivores, int carnivores, long grassTotal, int grassCells)
        {
            Tick = tick;
            Herbivores = herbivores;
            Carnivores = carnivores;
            GrassTotal = grassTotal;
            GrassCells = grassCells;
        }

        public long Tick { get; }

        public int Herbivores { get; }

        public int Carnivores { get; }

        public long GrassTotal { get; }

        public int GrassCells { get; }

        public int CountOf(Species species) => species switch
        {
            Species.Herbivore => Herbivores,
            Species.Carnivore => Carnivores,
            _ => GrassCells,
        };
    }

    /// <summary>個体数の系列。Tick 0（開始時）から 1 Tick に 1 点。読み取り専用の窓口で公開する（012）。</summary>
    public sealed class PopulationLog
    {
        private readonly List<Sample> _samples;

        internal PopulationLog()
            : this(new List<Sample>())
        {
        }

        private PopulationLog(List<Sample> samples)
        {
            _samples = samples;
            Samples = new ReadOnlyCollection<Sample>(_samples);
        }

        public IReadOnlyList<Sample> Samples { get; }

        public Sample Last => _samples[_samples.Count - 1];

        internal void Add(Sample sample) => _samples.Add(sample);

        internal void CopyFrom(PopulationLog other)
        {
            _samples.Clear();
            _samples.AddRange(other._samples);
        }
    }

    /// <summary>累計の出来事の数。効果音と結果の画面は前回との差から作る（039）。</summary>
    public sealed class Tally
    {
        internal readonly int[] BirthsBy = new int[2];
        internal readonly int[] StarvedBy = new int[2];
        internal readonly int[] OldAgeBy = new int[2];
        internal readonly int[] ReleasedBy = new int[2];
        internal readonly int[] CulledBy = new int[2];

        public int Predations { get; internal set; }

        /// <summary>捕食を試みて逃げられた数。</summary>
        public int Misses { get; internal set; }

        public int Sprouts { get; internal set; }

        /// <summary>当たった植える介入の回数。</summary>
        public int Planted { get; internal set; }

        /// <summary>当たった焼く介入の回数。</summary>
        public int Burned { get; internal set; }

        /// <summary>予定に積んだ後、当てる時点で拒否された介入の数。</summary>
        public int LateRefusals { get; internal set; }

        public int Births(Animal a) => BirthsBy[(int)a];

        public int Starved(Animal a) => StarvedBy[(int)a];

        public int OldAge(Animal a) => OldAgeBy[(int)a];

        public int Released(Animal a) => ReleasedBy[(int)a];

        public int Culled(Animal a) => CulledBy[(int)a];

        internal void CopyFrom(Tally o)
        {
            Predations = o.Predations;
            Misses = o.Misses;
            Sprouts = o.Sprouts;
            Planted = o.Planted;
            Burned = o.Burned;
            LateRefusals = o.LateRefusals;
            Array.Copy(o.BirthsBy, BirthsBy, 2);
            Array.Copy(o.StarvedBy, StarvedBy, 2);
            Array.Copy(o.OldAgeBy, OldAgeBy, 2);
            Array.Copy(o.ReleasedBy, ReleasedBy, 2);
            Array.Copy(o.CulledBy, CulledBy, 2);
        }
    }
}
