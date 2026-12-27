using System;
using Game.App;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。ミッション・軌道要素とメニュー。</summary>
    internal sealed class OrbitHud
    {
        private readonly VisualElement _victory;
        private readonly Label _lapName;
        private readonly Label _lapTitle;
        private readonly Label _lapGuide;
        private readonly Label _lapNotice;
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _mission;
        private readonly Label _elements;
        private readonly Label _peri;
        private readonly Label _apo;
        private readonly Label _ecc;
        private readonly VisualElement _results;
        private Spacecraft _shownShip;
        private readonly Label _notice;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Label _menuGuide;
        private bool _doneRow;
        private readonly Action<int, int> _clickItem;
        private readonly Action<Button, Action> _connectAnswer;
        private string _shownKey = string.Empty;

        public OrbitHud(VisualElement root, Action<int, int> clickItem, Action<Button, Action> connectAnswer)
        {
            _clickItem = clickItem;
            _connectAnswer = connectAnswer;
            _victory = root.Q("victory");
            _lapName = root.Q<Label>("lap-name");
            _lapTitle = root.Q<Label>("lap-title");
            _lapGuide = root.Q<Label>("lap-guide");
            _lapNotice = root.Q<Label>("lap-notice");
            _play = root.Q("play");
            _menu = root.Q("menu");
            _mission = root.Q<Label>("mission");
            _peri = root.Q<Label>("peri");
            _apo = root.Q<Label>("apo");
            _ecc = root.Q<Label>("ecc");
            _results = root.Q("results");
            _elements = root.Q<Label>("elements");
            _notice = root.Q<Label>("notice");
            root.Q<Label>("keys").text = Texts.FlightGuide;
            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            _menuGuide = root.Q<Label>("menu-guide");
        }

        internal VisualElement FirstItem => _items[0];

        internal VisualElement Items => _items;

        internal VisualElement Results => _results;

        internal void ShowTargets(int mission, OrbitalElements elements)
        {
            var status = Missions.Evaluate(mission, elements);
            SetTarget(_peri, $"近点 {elements.PeriapsisAlt:F2}", status.Periapsis);
            var apo = double.IsFinite(elements.ApoapsisAlt) ? $"{elements.ApoapsisAlt:F2}" : "脱出";
            SetTarget(_apo, $"遠点 {apo}", status.Apoapsis);
            SetTarget(_ecc, $"離心率 {elements.Eccentricity:F4}", status.Eccentricity);
        }

        private static void SetTarget(Label label, string value, bool? met)
        {
            label.EnableInClassList("met", met == true);
            label.text = met == true ? value + " OK" : value;
        }

        private void ShowResults(OrbitFlow flow)
        {
            _results.Clear();
            AddRow("ミッション", "近点高度", "遠点高度", "離心率", "速度", "残燃料", "飛行時間")
                .AddToClassList("header");
            for (var i = 0; i < flow.MissionCount; i++)
            {
                var record = flow.RecordAt(i);
                var orbit = record.Elements();
                AddRow(
                    $"{i + 1:D2}  {Missions.Name(i)}",
                    $"{orbit.PeriapsisAlt:F2}", $"{orbit.ApoapsisAlt:F2}", $"{orbit.Eccentricity:F4}",
                    $"{record.Speed:F2}", $"{record.Fuel / (double)Spacecraft.Scale:F1}", Texts.FlightTime(record.Tick));
            }
        }

        private VisualElement AddRow(params string[] cells)
        {
            var row = new VisualElement();
            row.AddToClassList("record-row");
            foreach (var cell in cells)
            {
                row.Add(new Label(cell));
            }

            row[0].AddToClassList("record-name");
            _results.Add(row);
            return row;
        }

        public void Show(OrbitFlow flow)
        {
            var lap = flow.Lap;
            _victory.style.display = lap == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (lap != null)
            {
                _shownKey = string.Empty;
                _play.style.display = DisplayStyle.None;
                _menu.style.display = DisplayStyle.None;
                _lapName.text = $"MISSION  {flow.Mission + 1:D2}    /    {Missions.Name(flow.Mission)}";
                _lapTitle.text = lap.Complete ? "MISSION CLEAR" : $"軌道投入成功   {(int)(lap.Phase * 100)}%";
                var next = flow.AllCleared ? "結果を見る" : "次のミッションへ";
                _lapGuide.text = lap.Complete ? $"　Enter で{next}" : "自動飛行で惑星を一周中";
                _lapNotice.text = flow.Notice ?? string.Empty;
                return;
            }

            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.MenuVersion,
                flow.SaveFailed,
                flow.Notice,
                flow.TotalFlightTicks);
            if (flow.Screen != FlowScreen.Flight && key == _shownKey && _shownShip == flow.Ship)
            {
                return;
            }

            _shownKey = key;
            _shownShip = flow.Ship;
            var playing = flow.Screen == FlowScreen.Flight;
            _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing)
            {
                _mission.text = Texts.MissionLine(flow.Mission) +
                    (flow.HoldCount > 0 ? $"　維持 {flow.HoldCount * 100 / OrbitFlow.HoldTicks}%" : string.Empty);
                var ship = flow.Ship;
                ShowTargets(flow.Mission, ship.Elements());
                _elements.text = $"高度 {ship.Altitude:F1}　速度 {ship.Speed:F1}　燃料 {ship.Fuel / (double)Spacecraft.Scale:F1}" +
                    $"　スロットル {flow.ThrottlePermille / 10}%{(ship.Thrusting && !ship.Stopped ? "　噴射中" : string.Empty)}　{flow.Warp}x";
                _notice.text = ship.Stopped ? flow.Notice :
                    ship.Fuel == 0 ? "燃料切れ　R でリトライ" :
                    flow.ThrustOn && flow.ThrottlePermille == 0 ? "推力オン　スロットル 0%" :
                    ship.Tick == 0 ? $"{flow.Notice}　Space で発進" :
                    flow.Notice ?? string.Empty;
                if (flow.SaveFailed)
                {
                    _notice.text += flow.UnsavedRecords > 0
                        ? $"　未保存の達成 {flow.UnsavedRecords} 件　Esc から保存" : "　未保存　Esc から再保存";
                }

                return;
            }

            var result = flow.Screen == FlowScreen.Result;
            _results.style.display = result ? DisplayStyle.Flex : DisplayStyle.None;
            if (result)
            {
                ShowResults(flow);
            }

            _title.text = result ? "ALL MISSIONS CLEAR" : Texts.Title;
            _subtitle.text = flow.Screen switch
            {
                FlowScreen.Result => "全ミッション達成　／　軌道投入時の記録",
                FlowScreen.OverwriteConfirm => "上書きの確認",
                FlowScreen.DiscardConfirm => "保存しない確認",
                FlowScreen.NewGameConfirm => "最初から始める確認",
                _ => Texts.Subtitle,
            };
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(flow.Config),
                FlowScreen.Result => $"合計飛行時間 {Texts.FlightTime(flow.TotalFlightTicks)}（リトライを含む）",
                FlowScreen.Paused when flow.UnsavedRecords > 0 => "一時停止中\n" + Texts.UnsavedRecords(flow.UnsavedRecords),
                FlowScreen.Paused => "一時停止中",
                FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm or FlowScreen.NewGameConfirm => flow.ConfirmMessage,
                _ => string.Empty,
            };

            // 押した行が結果に替わる間は、案内の高さも前のまま保つ。札は中央に置くので、縮むと隣の行が押した所へ動く
            if (flow.ShowsDoneRow != _doneRow)
            {
                _doneRow = flow.ShowsDoneRow;
                var height = _menuNotice.layout.height;
                _menuNotice.style.minHeight = _doneRow && float.IsFinite(height) ? height : StyleKeyword.Null;
            }

            _menuNotice.text = result && flow.SaveFailed
                ? $"{flow.Notice}\n未保存です。タイトルに戻ると今回の達成記録を失います。".TrimStart('\n')
                : flow.Notice ?? string.Empty;
            _items.Clear();
            var items = flow.CurrentItems;

            // 確認は横に並べて「やめる」を中央に置く。縦に並ぶ画面で押した所を続けて押しても、上書き・破棄に当たらない
            var version = flow.MenuVersion;
            var confirm = flow.Screen is FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm or FlowScreen.NewGameConfirm;
            _items.EnableInClassList("confirm", confirm);
            _menuGuide.text = confirm ? Texts.ConfirmGuide : Texts.MenuGuide;
            for (var i = 0; i < items.Length; i++)
            {
                var index = i;
                var button = new Button { text = items[i] };
                void Click() => _clickItem(version, index);
                if (flow.InConfirm) { _connectAnswer(button, Click); }
                else { button.clicked += Click; }
                button.AddToClassList("item");
                button.EnableInClassList("cursor", i == flow.Cursor);
                button.EnableInClassList("confirm-yes", confirm && i > 0);
                _items.Add(button);
            }

            // 保存の再試行・読み直しに成功すると 1 行増える。先に空けておき、続けて押したクリックが隣の行に当たらないようにする
            if ((result && flow.SaveFailed) || items[0] == Texts.Reread)
            {
                var space = new Label("　");
                space.AddToClassList("item");
                space.style.visibility = Visibility.Hidden;
                _items.Add(space);
            }
        }
    }
}
