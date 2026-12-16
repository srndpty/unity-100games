using System;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。補助表示は音が出せない環境の代替で、既定はオフ。</summary>
    internal sealed class EchoHud
    {
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _stage;
        private readonly Label _notice;
        private readonly VisualElement _assist;
        private readonly Label _arrow;
        private readonly VisualElement _distanceBar;
        private readonly Label _assistLabel;
        private readonly Label _debug;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Action<int> _clickItem;
        private string _shownKey = string.Empty;

        public EchoHud(VisualElement root, Action<int> clickItem)
        {
            _clickItem = clickItem;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _stage = root.Q<Label>("stage");
            _notice = root.Q<Label>("notice");
            _assist = root.Q("assist");
            _arrow = root.Q<Label>("arrow");
            _distanceBar = root.Q("distance-bar");
            _assistLabel = root.Q<Label>("assist-label");
            _debug = root.Q<Label>("debug");
            root.Q<Label>("keys").text = Texts.PlayGuide;
            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
        }

        public void Show(EchoFlow flow)
        {
            var run = flow.Run;
            var cue = run?.GoalCue();
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.HasSave,
                flow.Notice,
                flow.Assist,
                flow.DebugCues,
                run?.Stage,
                run?.Collisions,
                cue?.PanPermille / 50,
                cue?.DistanceUnits / 2048,
                cue?.Occlusions);
            if (key == _shownKey)
            {
                return;
            }

            _shownKey = key;
            var playing = flow.Screen == FlowScreen.Play;
            _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing && run != null && cue != null)
            {
                _stage.text = Texts.StageLine(run);
                _notice.text = flow.Notice ?? string.Empty;
                _assist.style.display = flow.Assist ? DisplayStyle.Flex : DisplayStyle.None;
                if (flow.Assist)
                {
                    // パンは前後を区別しないので、相対方位から全周の角度で指す（真後ろは下向き）。
                    _arrow.style.rotate = new Rotate(ArrowDegrees(cue.Value));
                    var closeness = Mathf.Clamp01(1f - (cue.Value.DistanceUnits / 81920f));
                    _distanceBar.style.width = 280 * closeness;
                    _distanceBar.style.backgroundColor = cue.Value.Occlusions > 0
                        ? new Color(0.85f, 0.55f, 0.3f)
                        : new Color(0.47f, 0.78f, 0.55f);
                    _assistLabel.text =
                        $"ゴールまで {cue.Value.DistanceUnits / 4096f:F1}m" +
                        (cue.Value.Occlusions > 0 ? $"　壁 {cue.Value.Occlusions} 枚越し" : "　遮蔽なし");
                }

                _debug.style.display = flow.DebugCues ? DisplayStyle.Flex : DisplayStyle.None;
                if (flow.DebugCues)
                {
                    var lines = new System.Collections.Generic.List<string>
                    {
                        Texts.CueLine("鐘", cue.Value),
                    };
                    for (var i = 0; i < run.Landmarks.Count; i++)
                    {
                        lines.Add(Texts.CueLine(
                            run.Landmarks[i].Kind == 0 ? "水音" : "風音", run.LandmarkCue(i)));
                    }

                    _debug.text = string.Join("\n", lines);
                }

                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(flow.Config),
                FlowScreen.StageClear when run != null =>
                    $"第 {run.Stage} 問を解きました。\n衝突 {run.TotalCollisions} 回",
                FlowScreen.Result when run != null => string.Join("\n", Texts.ResultLines(run)),
                FlowScreen.Paused => "一時停止中",
                _ => string.Empty,
            };
            _menuNotice.text = flow.Notice ?? string.Empty;
            _items.Clear();
            var items = flow.CurrentItems;
            for (var i = 0; i < items.Length; i++)
            {
                var index = i;
                var button = new Button(() => _clickItem(index)) { text = items[i] };
                button.AddToClassList("item");
                button.EnableInClassList("cursor", i == flow.Cursor);
                _items.Add(button);
            }
        }

        /// <summary>補助矢印の回転（度、右回りが正）。上向き = 正面。</summary>
        internal static float ArrowDegrees(SoundCue cue) => cue.RelativeYaw * 360f / 65536f;

        /// <summary>今の矢印の回転（度、テスト用）。</summary>
        internal float ArrowAngle => _arrow.style.rotate.value.angle.ToDegrees();
    }
}
