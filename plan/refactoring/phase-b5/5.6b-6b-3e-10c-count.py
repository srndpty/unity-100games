"""3e-10c の処理落ち監査の件数を、CSV だけから数え直す。

使い方：python plan/refactoring/phase-b5/5.6b-6b-3e-10c-count.py

- 列数は、実行記録（skip-raw.csv）の行数と、操作の組み合わせの掛け算の両方で出して照合する。
- 判定は、raw の「対照の結果・選び直しの時刻・承認の成立時刻」から組み直して、記録と照合する。
- skip.csv（結果が同じ確認画面を 1 行にまとめたもの）は「列数」と確認画面の展開の両方で数える。
"""
import collections
import csv
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
NAME = "5.6b-6b-3e-10c-"
KINDS = {"045": 5, "046": 4, "050": 4, "061": 5, "064": 5, "094": 7, "095": 7, "097": 2}
NO_CLICK = {"045", "061"}  # クリックで確認に答えられない
FIFO = {"045", "046", "050", "061", "064"}  # 登録順に当てる


def planned(game):
    """確認 1 種類あたりの (処理落ち, 1 Tick ずつの対照)。監査の引数の組み合わせから数える。"""
    click = game not in NO_CLICK
    s1 = (6 if click else 5) * (2 if click else 1) * 6
    s2 = 5 * (3 if game in FIFO else 4) if click else 0
    s3 = 2 * 4 * 2 * (3 if click else 2)
    s4 = 6 * 2 * 3
    s5 = 6 * 3
    return s1 * 2 + s2 * (2 if game in FIFO else 3) + s3 + s4 + s5, s1 + s2 + s3 + s4 + s5


def judge(row):
    """操作の時刻と対照だけから決めた期待に、実測を当てる。"""
    approved = row["結果"] == "承認"
    if row["対照の結果"] == "承認":
        return "正しい承認" if approved else "安全側の拒否"
    if not approved:
        return "取消・拒否"
    fresh = row["選び直しが当たる時刻"]
    return "正規の再選択" if fresh and float(row["承認の成立時刻"]) >= float(fresh) - 1e-6 else "誤承認"


def read(name):
    with open(HERE / (NAME + name), encoding="utf-8", newline="") as f:
        return list(csv.DictReader(f))


def main():
    raw, packed = read("skip-raw.csv"), read("skip.csv")
    ok = True
    total = collections.Counter()
    print("作品 処理落ち 対照 計 追加の対照 | 誤承認 正規の再選択 正しい承認 安全側の拒否 取消・拒否 | skip.csv 列数 展開")
    for game, kinds in KINDS.items():
        rows = [r for r in raw if r["作品"] == game]
        kind = collections.Counter(r["種別"] for r in rows)
        ids = {r["列ID"]: r for r in rows}
        stall = [r for r in rows if r["種別"] == "処理落ち"]
        verdict = collections.Counter(judge(r) for r in stall)
        mine = [r for r in packed if r["作品"] == game]
        counted = sum(int(r["列数"]) for r in mine)
        expanded = sum(len(r["確認画面"].split("；")) for r in mine)
        plan = [n * kinds for n in planned(game)]
        checks = {
            "列IDの重複なし": len(ids) == len(rows),
            "組み合わせの数と一致": plan == [kind["処理落ち"], kind["対照"]],
            "対照の結果が記録と一致": all(ids[r["対照の列ID"]]["結果"] == r["対照の結果"] for r in stall),
            "判定が記録と一致": all(judge(r) == r["判定"] for r in stall),
            "skip.csvの列数と一致": counted == expanded == len(stall),
            "skip.csvの判定と一致": verdict == sum((collections.Counter({r["判定"]: int(r["列数"])}) for r in mine), collections.Counter()),
        }
        bad = [k for k, v in checks.items() if not v]
        ok &= not bad
        v = [verdict[k] for k in ("誤承認", "正規の再選択", "正しい承認", "安全側の拒否", "取消・拒否")]
        line = [kind["処理落ち"], kind["対照"], kind["処理落ち"] + kind["対照"], kind["追加の対照"], *v, counted, expanded]
        total.update(dict(enumerate(line)))
        print(game, *line, "不一致：" + "、".join(bad) if bad else "照合OK")
    print("合計", *(total[i] for i in range(len(total))))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
