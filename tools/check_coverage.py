"""
列挙ツールの検証: InkSampler（本物の ink ランタイム）で出力された行・選択肢が、
訳ファイル（ink_lines.txt と ink_assembled.txt）のキーまたは正規表現で拾えるかを調べる。

使い方:
  py -3 tools/check_coverage.py <sample_lines.tsv> <訳ファイルのフォルダ> [未カバーの例を書き出すファイル]
"""
import importlib.util
import io
import os
import re
import sys
from collections import Counter

here = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("enum_ink", os.path.join(here, "enumerate_ink_lines.py"))
enum_ink = importlib.util.module_from_spec(spec)
spec.loader.exec_module(enum_ink)


def main():
    sample_path, folder = sys.argv[1], sys.argv[2]
    out_missing = sys.argv[3] if len(sys.argv) > 3 else None

    exact, regexes = set(), []
    for root, _, files in os.walk(folder):
        for fn in files:
            if not fn.endswith(".txt"):
                continue
            with open(os.path.join(root, fn), encoding="utf-8-sig") as f:
                for line in f:
                    line = line.rstrip("\n")
                    if not line or line.startswith("#") or line.startswith("//"):
                        continue
                    k = line.split("\t")[0]
                    if k.startswith("name:"):
                        continue
                    if k.startswith("r:"):
                        try:
                            regexes.append(re.compile(k[2:], re.S))
                        except re.error as e:
                            print("正規表現エラー:", k, e)
                        continue
                    exact.add(enum_ink.normalize(enum_ink.unescape(k)))

    keys = Counter()
    with open(sample_path, encoding="utf-8") as f:
        for line in f:
            line = line.rstrip("\n")
            if "\t" not in line:
                continue
            kind, text = line.split("\t", 1)
            if kind not in ("L", "C"):
                continue
            text = enum_ink.unescape(text)
            ln = enum_ink.Line((text,), 2, ("?", "", 0), "choice" if kind == "C" else "line")
            for segs, memo in enum_ink.keys_for_line(ln):
                if segs and all(isinstance(s, str) for s in segs):
                    keys[(kind, enum_ink.normalize("".join(segs)))] += 1

    covered_exact = covered_regex = 0
    missing = Counter()
    for (kind, key), n in keys.items():
        if key in exact:
            covered_exact += 1
            continue
        # 引用符つき台詞の選択肢はゲーム側で中身を引く
        inner = key[1:-1].strip() if len(key) > 1 and key[0] == '"' and key[-1] == '"' else None
        if inner and inner in exact:
            covered_exact += 1
            continue
        if any(r.match(key) for r in regexes):
            covered_regex += 1
            continue
        missing[(kind, key)] = n

    total = len(keys)
    cov = covered_exact + covered_regex
    print(f"ランタイムで出た文: {total} 種類")
    print(f"  完成文で一致: {covered_exact}  正規表現で一致: {covered_regex}  合計 {cov} ({100.0 * cov / max(total, 1):.1f}%)")
    print(f"  拾えなかった: {len(missing)}")
    for (kind, key), n in missing.most_common(30):
        print(f"    [{kind}] {key}")
    if out_missing:
        with open(out_missing, "w", encoding="utf-8") as f:
            for (kind, key), n in missing.most_common():
                f.write(f"{kind}\t{n}\t{key}\n")


if __name__ == "__main__":
    sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
    main()
