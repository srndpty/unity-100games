using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>1 つの依頼を設計図どおりに建てた通しの記録。</summary>
    public sealed class PlayReport
    {
        public int Brief { get; internal set; }
        public string BriefName { get; internal set; } = "";
        public int Commands { get; internal set; }
        public int Confirmed { get; internal set; }
        public long Spent { get; internal set; }
        public long Budget { get; internal set; }
        public bool Passed { get; internal set; }
        public uint HouseHash { get; internal set; }
        public IReadOnlyList<string> Failures { get; internal set; } = Array.Empty<string>();

        public override string ToString() =>
            $"依頼 {Brief}「{BriefName}」：{(Passed ? "合格" : "不合格")} 費用 {Spent}/{Budget} 確認 {Confirmed}/{Commands} 家 0x{HouseHash:X8} 失敗 {Failures.Count}";
    }

    /// <summary>
    /// 遊べるかの検証（ビルド前の検証とテストで使う）。依頼ごとに、操縦役が設計図を人と同じ入力で建て、
    /// 全ての命令が記録で受理され、予算内に収まり、最後の命令の前は合格せず、申告で合格する。
    /// 申告の前に一時停止から「保存してタイトルへ」→「続きから」で同じ家に戻り、全てを Undo すると空の家に戻る。
    /// </summary>
    public static class Playability
    {
        public static PlayReport Play(HouseConfig config, int brief)
        {
            var store = new MemorySaveStore();
            var flow = new BuildFlow(config, store);
            var plan = Blueprints.For(flow.Rules, brief);
            var failures = new List<string>();
            flow.StartBrief(brief);
            var b = flow.Builder!;
            var empty = b.HouseHash();
            var pilot = new Architect(plan);
            while (!pilot.Done)
            {
                if (pilot.Next == plan.Count - 1 && b.Evaluate().Passed) { failures.Add("最後の命令の前に合格しています"); }
                pilot.Step(flow);
            }

            failures.AddRange(pilot.Failures);
            var built = b.HouseHash();
            var report = new PlayReport
            {
                Brief = brief,
                BriefName = b.Brief.Name,
                Commands = pilot.Sent,
                Confirmed = pilot.Confirmed,
                Spent = b.Spent,
                Budget = b.Budget,
                HouseHash = built,
            };
            if (b.Spent > b.Budget) { failures.Add($"予算を超えています（{b.Spent} / {b.Budget}）"); }

            // 保存してタイトルへ → 続きから で同じ家
            Send(flow, Intent.KeyPress(InputKey.Back));
            Send(flow, Intent.Pick(PickTarget.Menu, BuildFlow.PauseSaveAndTitle, flow.PickVersion));
            if (flow.Screen != FlowScreen.Title) { failures.Add($"保存してタイトルへ戻れません（{flow.Screen}・{flow.Notice}）"); }
            Send(flow, Intent.Pick(PickTarget.Menu, BuildFlow.TitleContinue, flow.PickVersion));
            if (flow.Screen != FlowScreen.Editing || flow.Builder == null)
            {
                failures.Add($"続きから再開できません（{flow.Screen}・{flow.Notice}）");
                report.Failures = failures;
                return report;
            }

            if (flow.Builder.HouseHash() != built) { failures.Add("読み込んだ家が保存した家と違います"); }

            // 全てを Undo すると空の家（読み込んだ家は履歴がないので、元の Builder で確かめる）
            var undo = b.Clone();
            while (undo.Undo()) { }
            if (undo.HouseHash() != empty || undo.Spent != 0) { failures.Add($"全て取り消しても空の家に戻りません（費用 {undo.Spent}）"); }

            // 申告
            Send(flow, Intent.KeyPress(InputKey.Confirm));
            report.Passed = flow.Screen == FlowScreen.Result && flow.LastEvaluation != null && flow.LastEvaluation.Passed;
            if (!report.Passed)
            {
                var missing = new List<string>();
                if (flow.LastEvaluation != null)
                {
                    foreach (var r in flow.LastEvaluation.Results)
                    {
                        if (!r.Passed) { missing.Add(Texts.Requirement(r.Requirement)); }
                    }
                }

                failures.Add($"申告で合格しません：{string.Join("・", missing)}");
            }

            report.Failures = failures;
            return report;
        }

        /// <summary>全ての依頼の通し。失敗の理由を依頼の名前付きで返す（空なら遊べる）。</summary>
        public static IReadOnlyList<string> Check(HouseConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = new List<string>(config.Validate());
            if (errors.Count > 0) { return errors; }
            var rules = HouseRules.Create(config);
            for (var i = 0; i < rules.Briefs.Count && i < Blueprints.Count; i++)
            {
                PlayReport report;
                try { report = Play(config, i); }
                catch (ArgumentException e)
                {
                    errors.Add($"「{rules.Briefs[i].Name}」：設計図を建てられません（{e.Message}）");
                    continue;
                }

                foreach (var f in report.Failures) { errors.Add($"「{report.BriefName}」：{f}"); }
            }

            if (rules.Briefs.Count != Blueprints.Count) { errors.Add($"依頼 {rules.Briefs.Count} 件に設計図が {Blueprints.Count} 件です"); }
            return errors;
        }

        private static void Send(BuildFlow flow, Intent intent)
        {
            flow.Enqueue(intent);
            flow.FlushIntents();
        }
    }
}
