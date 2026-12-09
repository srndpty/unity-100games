using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>全 5 問の固定問題定義・検証済み参照解・段階的ヒント。</summary>
    public static class PuzzleCatalog
    {
        private static readonly string[] _p01Refs =
        {
            "GRAB\nRIGHT\nRIGHT\nRIGHT\nRIGHT\nDROP\nLEFT\nLEFT\nLEFT\nLEFT",
        };

        private static readonly string[] _p01Hints =
        {
            "ヒント1：まず足元の鉱石を GRAB で掴み、RIGHT で右へ 4 マス移動しよう。",
            "ヒント2：OUT マスで DROP すると納品完了。次のループに備えて LEFT で 4 マス戻ろう。",
            "ヒント3：GRAB → RIGHT×4 → DROP → LEFT×4（計 10 命令）で自動ループし 3 個納品できる。",
        };

        private static readonly string[] _p02Refs =
        {
            "GRAB\nUP\nRIGHT\nRIGHT\nRIGHT\nDROP\nGRAB\nRIGHT\nRIGHT\nDOWN\nDROP\nUP\nLEFT\nLEFT\nLEFT\nLEFT\nLEFT\nDOWN",
        };

        private static readonly string[] _p02Hints =
        {
            "ヒント1：加工機(PROC)へ鉱石を DROP すると、その場で精錬鉄へ変化する。直後に GRAB で拾おう。",
            "ヒント2：上段の行（y=2）を通ると、壁を避けながら精錬炉と納品口を最短で結べる。",
            "ヒント3：納品後は UP → LEFT×5 → DOWN で供給口(0,1)へ戻ると 18 命令で収まる。",
        };

        private static readonly string[] _p03Refs =
        {
            "GRAB\nRIGHT\nRIGHT\nRIGHT\nRIGHT\nDROP\nLEFT\nLEFT\nLEFT\nLEFT\nSYNC",
            "WAIT\nGRAB\nDOWN\nDOWN\nDOWN\nDOWN\nDROP\nUP\nUP\nUP\nUP\nSYNC",
        };

        private static readonly string[] _p03Hints =
        {
            "ヒント1：両機が同時に出発すると Cycle 3 で中央(2,2)に同時進入して衝突する。",
            "ヒント2：Bot B の先頭に WAIT を 1 つ入れると、1 サイクルずれて中央を安全に通過できる。",
            "ヒント3：両機の末尾に SYNC を置くと、2 周目以降もタイミングがずれず安定して往復できる。",
        };

        private static readonly string[] _p04Refs =
        {
            "GRAB\nRIGHT\nRIGHT\nDROP\nGRAB\nRIGHT\nDROP\nLEFT\nLEFT\nLEFT\nSYNC",
            "WAIT\nWAIT\nWAIT\nWAIT\nLEFT\nLEFT\nWAIT\nLEFT\nGRAB\nRIGHT\nDROP\nGRAB\nRIGHT\nRIGHT\nDROP\nSYNC",
        };

        private static readonly string[] _p04Hints =
        {
            "ヒント1：Bot A は (0,1)→(2,1)で精錬→(3,1)へ DROP→退避。Bot B が (3,1) へ入る前に退避を済ませよう。",
            "ヒント2：Bot A が (3,1) に DROP するのは Cycle 7。Bot B は Cycle 8 で (3,1) へ入ると衝突せずに拾える。",
            "ヒント3：両機の末尾に SYNC を置けば、サイクル長の差を揃えて 3 個連続でリレー納品できる。",
        };

        private static readonly string[] _p05Refs =
        {
            "GRAB\nRIGHT\nRIGHT\nDROP\nGRAB\nRIGHT\nDOWN\nDROP\nUP\nLEFT\nLEFT\nLEFT\nSYNC",
            "GRAB\nRIGHT\nRIGHT\nRIGHT\nWAIT\nWAIT\nWAIT\nWAIT\nUP\nDROP\nGRAB\nRIGHT\nRIGHT\nRIGHT\nDROP\nDOWN\nLEFT\nLEFT\nLEFT\nLEFT\nLEFT\nLEFT\nSYNC",
        };

        private static readonly string[] _p05Hints =
        {
            "ヒント1：組立機(COMB)は 1 つ目の素材を保持し、2 つ目の対応素材を DROP した瞬間に完成品へ合成する。",
            "ヒント2：Bot A は Cycle 8 で (3,2) に部品を置いて Cycle 9 で上へ退避。Bot B は (3,1) で待機し Cycle 9 で (3,2) へ入ろう。",
            "ヒント3：Bot B がコアを DROP して合成→GRAB で完成品を拾って (6,2) へ納品し、末尾を SYNC で揃えよう。",
        };

        private static readonly PuzzleSpec[] _puzzles = BuildPuzzles();
        private static readonly ReadOnlyCollection<PuzzleSpec> _puzzlesView = Array.AsReadOnly(_puzzles);

        public static IReadOnlyList<PuzzleSpec> All => _puzzlesView;

        public static int Count => _puzzles.Length;

        public static PuzzleSpec Get(int index) => _puzzles[index];

        private static PuzzleSpec[] BuildPuzzles() =>
            new[]
            {
                BuildP01(),
                BuildP02(),
                BuildP03(),
                BuildP04(),
                BuildP05(),
            };

        private static TileCell[] MakeGrid(int width, int height)
        {
            var tiles = new TileCell[width * height];
            for (int i = 0; i < tiles.Length; i++)
            {
                tiles[i] = TileCell.Floor();
            }

            return tiles;
        }

        private static void Set(TileCell[] tiles, int width, int x, int y, TileCell cell) =>
            tiles[(y * width) + x] = cell;

        private static PuzzleSpec BuildP01()
        {
            const int w = 5;
            const int h = 3;
            var tiles = MakeGrid(w, h);
            Set(tiles, w, 0, 1, TileCell.Input(ItemKind.Raw));
            Set(tiles, w, 4, 1, TileCell.Output(ItemKind.Raw, 3));

            return new PuzzleSpec(
                0,
                "P01",
                "基礎搬送",
                "供給口(IN)の鉱石を掴み、納品口(OUT)へ 3 個運ぼう。命令列の末尾まで進むと先頭へループする。",
                w,
                h,
                tiles,
                new[] { new ActuatorStart(0, "Bot A", new Vec2i(0, 1)) },
                parCycles: 28,
                parOps: 10,
                _p01Refs,
                _p01Hints);
        }

        private static PuzzleSpec BuildP02()
        {
            const int w = 6;
            const int h = 3;
            var tiles = MakeGrid(w, h);
            Set(tiles, w, 0, 1, TileCell.Input(ItemKind.Raw));
            Set(tiles, w, 2, 1, TileCell.Wall());
            Set(tiles, w, 3, 2, TileCell.Processor(ItemKind.Raw, ItemKind.Refined));
            Set(tiles, w, 5, 1, TileCell.Output(ItemKind.Refined, 3));

            return new PuzzleSpec(
                1,
                "P02",
                "精錬ライン",
                "中央の壁を迂回し、精錬炉(PROC)で鉱石を精錬鉄へ加工してから納品口(OUT)へ 3 個運ぼう。",
                w,
                h,
                tiles,
                new[] { new ActuatorStart(0, "Bot A", new Vec2i(0, 1)) },
                parCycles: 50,
                parOps: 18,
                _p02Refs,
                _p02Hints);
        }

        private static PuzzleSpec BuildP03()
        {
            const int w = 5;
            const int h = 5;
            var tiles = MakeGrid(w, h);
            Set(tiles, w, 1, 1, TileCell.Wall());
            Set(tiles, w, 1, 3, TileCell.Wall());
            Set(tiles, w, 3, 1, TileCell.Wall());
            Set(tiles, w, 3, 3, TileCell.Wall());
            Set(tiles, w, 0, 2, TileCell.Input(ItemKind.Blue));
            Set(tiles, w, 4, 2, TileCell.Output(ItemKind.Blue, 2));
            Set(tiles, w, 2, 4, TileCell.Input(ItemKind.Amber));
            Set(tiles, w, 2, 0, TileCell.Output(ItemKind.Amber, 2));

            return new PuzzleSpec(
                2,
                "P03",
                "交差レーン",
                "2 台のボットが中央(2,2)で交差する。同時占有を避け、青素材と橙素材を各 2 個納品しよう。",
                w,
                h,
                tiles,
                new[]
                {
                    new ActuatorStart(0, "Bot A", new Vec2i(0, 2)),
                    new ActuatorStart(1, "Bot B", new Vec2i(2, 4)),
                },
                parCycles: 22,
                parOps: 24,
                _p03Refs,
                _p03Hints);
        }

        private static PuzzleSpec BuildP04()
        {
            const int w = 7;
            const int h = 3;
            var tiles = MakeGrid(w, h);
            Set(tiles, w, 3, 0, TileCell.Wall());
            Set(tiles, w, 3, 2, TileCell.Wall());
            Set(tiles, w, 0, 1, TileCell.Input(ItemKind.Raw));
            Set(tiles, w, 2, 1, TileCell.Processor(ItemKind.Raw, ItemKind.Refined));
            Set(tiles, w, 4, 1, TileCell.Processor(ItemKind.Refined, ItemKind.Part));
            Set(tiles, w, 6, 1, TileCell.Output(ItemKind.Part, 3));

            return new PuzzleSpec(
                3,
                "P04",
                "二段加工リレー",
                "Bot A が鉱石を精錬して中央(3,1)へ置き、Bot B が受け取って部品へ加工・納品(3 個)しよう。",
                w,
                h,
                tiles,
                new[]
                {
                    new ActuatorStart(0, "Bot A", new Vec2i(0, 1)),
                    new ActuatorStart(1, "Bot B", new Vec2i(6, 1)),
                },
                parCycles: 48,
                parOps: 28,
                _p04Refs,
                _p04Hints);
        }

        private static PuzzleSpec BuildP05()
        {
            const int w = 7;
            const int h = 5;
            var tiles = MakeGrid(w, h);
            Set(tiles, w, 0, 3, TileCell.Input(ItemKind.Raw));
            Set(tiles, w, 2, 3, TileCell.Processor(ItemKind.Raw, ItemKind.Part));
            Set(tiles, w, 0, 1, TileCell.Input(ItemKind.Core));
            Set(tiles, w, 3, 2, TileCell.Combiner(ItemKind.Part, ItemKind.Core, ItemKind.Unit));
            Set(tiles, w, 6, 2, TileCell.Output(ItemKind.Unit, 3));

            return new PuzzleSpec(
                4,
                "P05",
                "同期組立工場",
                "Bot A が部品(Part)を組立機(3,2)へ投入し、Bot B がコア(Core)を合成して完成品(Unit)を 3 個納品しよう。",
                w,
                h,
                tiles,
                new[]
                {
                    new ActuatorStart(0, "Bot A", new Vec2i(0, 3)),
                    new ActuatorStart(1, "Bot B", new Vec2i(0, 1)),
                },
                parCycles: 64,
                parOps: 38,
                _p05Refs,
                _p05Hints);
        }
    }
}
