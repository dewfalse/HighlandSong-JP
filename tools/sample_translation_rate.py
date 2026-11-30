"""
InkSampler（本物の ink ランタイム）が出力した行・選択肢のうち、今の訳ファイルで実際に訳せる割合を測る。
check_coverage.py が「キーやルールがあるか」を見るのに対し、こちらは「訳が入っていて、部品まで訳せるか」を見る。

使い方:
  py -3 -I tools/sample_translation_rate.py <sample_lines.tsv> [未訳を書き出すファイル]
"""
import collections
import importlib.util
import io
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("ur", os.path.join(HERE, "untranslated_report.py"))
ur = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ur)
spec2 = importlib.util.spec_from_file_location("enum_ink", os.path.join(HERE, "enumerate_ink_lines.py"))
enum_ink = importlib.util.module_from_spec(spec2)
spec2.loader.exec_module(enum_ink)

INSTRUCTION = re.compile(r"^>>>\s*([A-Z][A-Z ]*?)\s*(?::\s*(.*))?$")
TAG_ONLY = re.compile(r"^\s*$")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    db = ur.Db()
    db.load_dir(os.path.join(HERE, "..", "translations"))
    total = ok = 0
    missing = collections.Counter()
    seen = {}
    with io.open(sys.argv[1], encoding="utf-8-sig") as f:
        for line in f:
            parts = line.rstrip("\n").split("\t", 1)
            if len(parts) < 2 or parts[0] not in ("L", "C"):
                continue
            kind, text = parts[0], enum_ink.unescape(parts[1])
            # 抽出ツールと同じ規則で「画面に出る文字列」に分ける（話者名・命令・デバッグ表示を除く）
            ln = enum_ink.Line((text,), 2, ("?", "", 0), "choice" if kind == "C" else "line")
            for segs, memo in enum_ink.keys_for_line(ln):
                if not segs or not all(isinstance(x, str) for x in segs):
                    continue
                key = enum_ink.normalize("".join(segs))
                if not key:
                    continue
                if key not in seen:
                    seen[key] = ur.lookup(db, key) is not None
                total += 1
                if seen[key]:
                    ok += 1
                else:
                    missing[key] += 1
    uniq = len(seen)
    uniq_ok = sum(1 for v in seen.values() if v)
    print(f"表示回数ベース: {ok}/{total} = {ok / max(total, 1):.1%}")
    print(f"異なる文ベース: {uniq_ok}/{uniq} = {uniq_ok / max(uniq, 1):.1%}")
    out = sys.argv[2] if len(sys.argv) > 2 else None
    if out:
        with io.open(out, "w", encoding="utf-8") as w:
            for t, c in missing.most_common():
                w.write(f"{c}\t{t}\n")
    for t, c in missing.most_common(40):
        print(f"{c:5d}  {t[:120]}")


if __name__ == "__main__":
    main()
