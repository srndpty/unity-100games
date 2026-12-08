#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 盤の描画（Prefab）。土台・マスの板（種類の色）・止まったマスの光・4 つの駒・手番の人の輪（黄）・「あなた」の輪・輪の内側のサイコロ（本体と 7 つの目）を、
    /// 描画順を分けた部品で持つ。部品の位置と色は Core の盤から <see cref="KorokoroLayout.SquareWorld"/>・<see cref="PieceWorld"/>・<see cref="TileColor"/>・<see cref="PipOffset"/>
    /// で決め、試合の始め（全員スタート、サイコロなし）の表示で Prefab に置いてある（プレイ前から Scene ビューで見える）。照合（<see cref="Mismatch"/>）は同じ関数の値と比べる（027）。
    /// 毎フレーム Flow の盤の写し（<see cref="BoardView"/>）をそのまま描く（補間しない）。
    /// <list type="bullet">
    /// <item>駒は座席ごとにマスの下側の 2 × 2 へずらし、同じマスでも重ならない（上側はマスの札）。休みの人は薄く描く。</item>
    /// <item>サイコロ：人が選んでいる間は選んだ種類の色の無地、振った後は出た目。通常は白、小は青。</item>
    /// </list>
    /// </summary>
    public sealed class KorokoroStage : MonoBehaviour
    {
        public const int BaseOrder = 0;
        public const int GlowOrder = 1;
        public const int TileOrder = 2;
        public const int MoverOrder = 3;
        public const int PieceOrder = 4;
        public const int YouOrder = 5;
        public const int DieOrder = 6;
        public const int PipOrder = 7;

        public const float TileScale = 0.9f;
        public const float GlowScale = 1.08f;
        public const float PieceScale = 0.56f;

        /// <summary>駒の列（マスの中心から左右へ）と段（上の段・下の段）。マスの上側は札（HUD）に空ける。</summary>
        public const float PieceColumn = 0.17f;

        public const float PieceTopRow = 0.02f;
        public const float PieceBottomRow = -0.28f;

        /// <summary>マスの札の、マスの中心からの高さ。</summary>
        public const float TagRise = 0.3f;

        public const float MoverScale = 0.6f;
        public const float YouScale = 0.44f;
        public const float DieScale = 1.3f;
        public const float PipSpread = 0.32f;
        public const float PipScale = 0.42f;
        public const int Pips = 7;

        /// <summary>休みの人の駒の不透明度。</summary>
        public const float RestingAlpha = 0.4f;

        public static readonly Color BaseColor = new(0.13f, 0.20f, 0.17f, 1f);
        public static readonly Color LandGlow = new(1f, 0.92f, 0.45f, 1f);
        public static readonly Color MoverGlow = new(1f, 0.95f, 0.55f, 0.75f);
        public static readonly Color YouColor = Color.white;
        public static readonly Color NormalDie = new(0.97f, 0.96f, 0.92f, 1f);
        public static readonly Color SmallDie = new(0.42f, 0.70f, 1f, 1f);
        public static readonly Color PipColor = new(0.10f, 0.11f, 0.16f, 1f);

        /// <summary>座席の駒の色（黄・空色・桃・黄緑）。HUD の表と同じ。</summary>
        public static readonly Color[] SeatColors =
        {
            new(1f, 0.84f, 0.20f, 1f), new(0.30f, 0.75f, 1f, 1f), new(1f, 0.45f, 0.75f, 1f), new(0.55f, 0.95f, 0.40f, 1f),
        };

        // 目の位置：0 左上・1 右上・2 左中・3 中央・4 右中・5 左下・6 右下
        private static readonly Vector2[] _pipOffsets =
        {
            new(-1f, 1f), new(1f, 1f), new(-1f, 0f), new(0f, 0f), new(1f, 0f), new(-1f, -1f), new(1f, -1f),
        };

        private static readonly int[][] _faces =
        {
            new[] { 3 }, new[] { 1, 5 }, new[] { 1, 3, 5 }, new[] { 0, 1, 5, 6 }, new[] { 0, 1, 3, 5, 6 }, new[] { 0, 1, 2, 4, 5, 6 },
        };

        private static readonly Vector2[] _seatCorners = { new(-1f, 1f), new(1f, 1f), new(-1f, -1f), new(1f, -1f) };

        [SerializeField] private SpriteRenderer? _base;
        [SerializeField] private SpriteRenderer[] _tiles = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _landGlow;
        [SerializeField] private SpriteRenderer? _moverGlow;
        [SerializeField] private SpriteRenderer[] _pieces = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _you;
        [SerializeField] private SpriteRenderer? _die;
        [SerializeField] private SpriteRenderer[] _pips = Array.Empty<SpriteRenderer>();

        public SpriteRenderer[] Tiles => _tiles;

        public SpriteRenderer[] Pieces => _pieces;

        public SpriteRenderer LandGlowRenderer => _landGlow!;

        public SpriteRenderer MoverGlowRenderer => _moverGlow!;

        public SpriteRenderer YouRenderer => _you!;

        public SpriteRenderer Die => _die!;

        public SpriteRenderer[] PipRenderers => _pips;

        /// <summary>シーン生成が部品をつなぐ。</summary>
        public void Assign(SpriteRenderer boardBase, SpriteRenderer[] tiles, SpriteRenderer landGlow, SpriteRenderer moverGlow, SpriteRenderer[] pieces, SpriteRenderer you, SpriteRenderer die, SpriteRenderer[] pips)
        {
            _base = boardBase;
            _tiles = tiles;
            _landGlow = landGlow;
            _moverGlow = moverGlow;
            _pieces = pieces;
            _you = you;
            _die = die;
            _pips = pips;
        }

        public static Color TileColor(SquareKind kind) => kind switch
        {
            SquareKind.Start => new Color(0.90f, 0.90f, 0.92f, 1f),
            SquareKind.Blue => new Color(0.22f, 0.42f, 0.82f, 1f),
            SquareKind.Red => new Color(0.80f, 0.24f, 0.24f, 1f),
            SquareKind.Lucky => new Color(0.82f, 0.62f, 0.10f, 1f),
            SquareKind.Forward => new Color(0.18f, 0.60f, 0.34f, 1f),
            SquareKind.Back => new Color(0.50f, 0.32f, 0.72f, 1f),
            SquareKind.Swap => new Color(0.12f, 0.58f, 0.62f, 1f),
            SquareKind.Donate => new Color(0.72f, 0.42f, 0.18f, 1f),
            SquareKind.Rest => new Color(0.40f, 0.43f, 0.48f, 1f),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        /// <summary>座席の駒の位置（マスの中心から座席ごとに下側の 2 × 2 へずらす）。</summary>
        public static Vector3 PieceWorld(BoardLayout board, int square, int seat)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            var corner = _seatCorners[seat];
            return KorokoroLayout.SquareWorld(board, square) + new Vector3(corner.x * PieceColumn, corner.y > 0f ? PieceTopRow : PieceBottomRow, 0f);
        }

        /// <summary>目の、サイコロの中心からの位置。</summary>
        public static Vector3 PipOffset(int pip) => new(_pipOffsets[pip].x * PipSpread, _pipOffsets[pip].y * PipSpread, 0f);

        /// <summary>出目 <paramref name="face"/>（1〜6）で目 <paramref name="pip"/> を描くか。</summary>
        public static bool PipVisible(int face, int pip) => face >= 1 && face <= _faces.Length && Array.IndexOf(_faces[face - 1], pip) >= 0;

        public static Color DieColor(DieKind kind) => kind == DieKind.Small ? SmallDie : NormalDie;

        /// <summary>サイコロの表示：見せないなら null、無地なら目 0。</summary>
        public static (DieKind Kind, int Face)? DieShown(PartyFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Match == null || flow.Screen is FlowScreen.Title or FlowScreen.HowTo) { return null; }
            if (flow.CanRoll) { return (flow.SelectedDie, 0); }
            return flow.View.Face > 0 ? (flow.View.Die, flow.View.Face) : null;
        }

        /// <summary>光らせる人（手番の人、演出中なら動いている人）。いなければ −1。</summary>
        public static int Highlighted(PartyFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Match == null || flow.Screen is not (FlowScreen.Playing or FlowScreen.Paused)) { return -1; }
            if (flow.TurnSeat >= 0) { return flow.TurnSeat; }
            return flow.Phase == PlayPhase.Animating ? flow.View.Mover : -1;
        }

        /// <summary>Prefab の部品が盤と一致するか（試合の始めの表示で）。一致すれば null、違えば理由。</summary>
        public string? Mismatch()
        {
            var board = StandardBoard.Create();
            if (_base == null || _base.sprite == null || _base.sortingOrder != BaseOrder) { return "土台がありません"; }
            if (_tiles.Length != board.Count) { return $"マスの板は {board.Count} 枚"; }
            for (var s = 0; s < board.Count; s++)
            {
                var t = _tiles[s];
                if (t == null || t.sprite == null || t.sortingOrder != TileOrder) { return $"マス {s} の板がありません"; }
                if ((t.transform.position - KorokoroLayout.SquareWorld(board, s)).sqrMagnitude > 1e-6f) { return $"マス {s} の位置が盤と違います"; }
                if (!Same(t.color, TileColor(board.KindAt(s)))) { return $"マス {s} の色が種類（{board.KindAt(s)}）と違います"; }
            }

            if (_landGlow == null || _landGlow.sprite == null || _landGlow.sortingOrder != GlowOrder) { return "止まったマスの光がありません"; }
            if (_moverGlow == null || _moverGlow.sprite == null || _moverGlow.sortingOrder != MoverOrder) { return "手番の光がありません"; }
            if (_you == null || _you.sprite == null || _you.sortingOrder != YouOrder) { return "あなたの輪がありません"; }
            if (_pieces.Length != PartyConfig.Players) { return $"駒は {PartyConfig.Players} 個"; }
            for (var p = 0; p < _pieces.Length; p++)
            {
                if (_pieces[p] == null || _pieces[p].sprite == null || _pieces[p].sortingOrder != PieceOrder) { return $"駒 {p} がありません"; }
                if ((_pieces[p].transform.position - PieceWorld(board, 0, p)).sqrMagnitude > 1e-6f) { return $"駒 {p} がスタートにいません"; }
                if (!Same(_pieces[p].color, SeatColors[p])) { return $"駒 {p} の色が違います"; }
            }

            if (_die == null || _die.sprite == null || _die.sortingOrder != DieOrder) { return "サイコロがありません"; }
            if ((_die.transform.position - KorokoroLayout.InnerCenter).sqrMagnitude > 1e-6f) { return "サイコロが輪の内側の中央にありません"; }
            if (_pips.Length != Pips) { return $"サイコロの目は {Pips} 個"; }
            for (var i = 0; i < Pips; i++)
            {
                if (_pips[i] == null || _pips[i].sprite == null || _pips[i].sortingOrder != PipOrder) { return $"目 {i} がありません"; }
                if ((_pips[i].transform.position - (KorokoroLayout.InnerCenter + PipOffset(i))).sqrMagnitude > 1e-6f) { return $"目 {i} の位置が違います"; }
            }

            if (_die.enabled || _landGlow.enabled || _moverGlow.enabled) { return "試合の始めの表示ではありません（サイコロと光は隠す）"; }
            return null;
        }

        private static bool Same(Color a, Color b) => Mathf.Abs(a.r - b.r) < 1e-4f && Mathf.Abs(a.g - b.g) < 1e-4f && Mathf.Abs(a.b - b.b) < 1e-4f && Mathf.Abs(a.a - b.a) < 1e-4f;

        /// <summary>試合の始め（タイトル）の表示：全員スタート、サイコロと光なし。シーン生成も Prefab に焼くのに使う。</summary>
        public void ShowStart(BoardLayout board)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            for (var p = 0; p < _pieces.Length; p++) { PlacePiece(board, p, 0, false); }
            ShowDie(null);
            _landGlow!.enabled = false;
            _moverGlow!.enabled = false;
        }

        public void Show(PartyFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var board = flow.Board;
            if (flow.Match == null || flow.Screen is FlowScreen.Title or FlowScreen.HowTo)
            {
                ShowStart(board);
                return;
            }

            var view = flow.View;
            for (var p = 0; p < _pieces.Length; p++) { PlacePiece(board, p, view.SquareOf(p), view.RestingOf(p)); }

            var landed = view.LandedSquare;
            _landGlow!.enabled = landed >= 0;
            if (landed >= 0) { _landGlow.transform.position = KorokoroLayout.SquareWorld(board, landed); }

            var lit = Highlighted(flow);
            _moverGlow!.enabled = lit >= 0;
            if (lit >= 0) { _moverGlow.transform.position = PieceWorld(board, view.SquareOf(lit), lit); }

            ShowDie(DieShown(flow));
        }

        private void PlacePiece(BoardLayout board, int seat, int square, bool resting)
        {
            var at = PieceWorld(board, square, seat);
            _pieces[seat].transform.position = at;
            var c = SeatColors[seat];
            c.a = resting ? RestingAlpha : 1f;
            _pieces[seat].color = c;
            if (seat == PartyFlow.HumanSeat) { _you!.transform.position = at; }
        }

        private void ShowDie((DieKind Kind, int Face)? shown)
        {
            _die!.enabled = shown != null;
            if (shown is { } s) { _die.color = DieColor(s.Kind); }
            for (var i = 0; i < _pips.Length; i++) { _pips[i].enabled = shown is { } d && PipVisible(d.Face, i); }
        }
    }
}
