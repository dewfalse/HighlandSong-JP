"""
下訳づくりの補助。

  py -3 tools/drafts.py stats
      訳ファイルごとの訳済み件数を表示する。
  py -3 tools/drafts.py export <訳ファイル> [開始行] [件数] [--section 名前]
      未訳の行を「行番号<TAB>英語<TAB># メモ」の形で表示する（ノットの見出しつき）。
  py -3 tools/drafts.py apply <訳のファイル> [--mark 下訳] [--force]
      「英語<TAB>日本語」の行を読み、translations/ 内の同じ原文の行に訳を書き込む。
      既に訳がある行は --force を付けたときだけ上書きする。メモ欄に --mark の文字を付ける。
  py -3 tools/drafts.py numbers
      ink_assembled.txt の「関数の出力」にある数の英語表記（eight, twenty-three など）に数字を入れる。
"""
import io
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
TR = os.path.normpath(os.path.join(HERE, "..", "translations"))
WS = re.compile(r"[ \t\u00a0]+")


def normalize(s):
    s = s.replace("\r\n", "\n").replace("\r", "\n")
    s = WS.sub(" ", s)
    if "\n" in s:
        s = "\n".join(x.strip() for x in s.split("\n"))
    return s.strip()


def unescape(s):
    out, i = [], 0
    while i < len(s):
        if s[i] == "\\" and i + 1 < len(s) and s[i + 1] in "nt\\":
            out.append({"n": "\n", "t": "\t", "\\": "\\"}[s[i + 1]])
            i += 2
            continue
        out.append(s[i])
        i += 1
    return "".join(out)


def escape(s):
    return s.replace("\\", "\\\\").replace("\t", "\\t").replace("\n", "\\n")


def tr_files():
    return sorted(os.path.join(TR, f) for f in os.listdir(TR) if f.endswith(".txt"))


def read_lines(path):
    with open(path, encoding="utf-8-sig") as f:
        return f.read().split("\n")


def write_lines(path, lines):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))


def parse(line):
    """(key, value, memo) か None"""
    if not line or line.startswith("#") or line.startswith("//") or "\t" not in line:
        return None
    parts = line.split("\t")
    key = parts[0]
    val = parts[1] if len(parts) > 1 else ""
    memo = "\t".join(parts[2:]) if len(parts) > 2 else ""
    return key, val, memo


def cmd_stats():
    for path in tr_files():
        total = done = draft = 0
        for line in read_lines(path):
            p = parse(line)
            if not p:
                continue
            total += 1
            if p[1].strip():
                done += 1
                if "下訳" in p[2]:
                    draft += 1
        print(f"{os.path.basename(path):24s} 訳あり {done:5d} / {total:5d}（うち下訳 {draft}）")


def cmd_export(args):
    path = args[0] if os.path.isabs(args[0]) else os.path.join(TR, args[0])
    start = int(args[1]) if len(args) > 1 and args[1].isdigit() else 1
    count = int(args[2]) if len(args) > 2 and args[2].isdigit() else 200
    section = None
    if "--section" in args:
        section = args[args.index("--section") + 1]
    lines = read_lines(path)
    out = 0
    cur = None
    in_section = section is None
    for n, line in enumerate(lines, 1):
        if line.startswith("# ====="):
            cur = line
            if section is not None:
                in_section = f"===== {section} =====" in line or f"===== {section}() =====" in line
            continue
        if n < start or not in_section:
            continue
        p = parse(line)
        if not p or p[1].strip():
            continue
        if cur:
            print(cur)
            cur = None
        print(f"{n}\t{p[0]}\t{p[2]}")
        out += 1
        if out >= count:
            print(f"# （続きは {n + 1} 行目から）")
            return
    print("# （ここまで）")


def cmd_apply(args):
    src = args[0]
    mark = "下訳"
    if "--mark" in args:
        mark = args[args.index("--mark") + 1]
    force = "--force" in args
    pending = {}
    order = []
    for line in read_lines(src):
        if not line.strip() or line.startswith("#"):
            continue
        if "\t" not in line:
            print("形式エラー（タブなし）: " + line[:80])
            continue
        k, v = line.split("\t", 1)
        v = v.split("\t")[0]
        nk = normalize(unescape(k))
        if not v.strip():
            continue
        if nk not in pending:
            order.append(nk)
        pending[nk] = v
    applied = skipped = 0
    found = set()
    for path in tr_files():
        lines = read_lines(path)
        changed = False
        for i, line in enumerate(lines):
            p = parse(line)
            if not p:
                continue
            key = p[0] if p[0].startswith("r:") else normalize(unescape(p[0]))
            if key not in pending:
                continue
            found.add(key)
            if p[1].strip() and not force:
                skipped += 1
                continue
            memo = p[2] if p[2] else "#"
            if mark and mark not in memo:
                memo = (memo.rstrip() + " " + mark) if memo.strip() != "#" else "# " + mark
            lines[i] = f"{p[0]}\t{pending[key]}\t{memo}"
            changed = True
            applied += 1
        if changed:
            write_lines(path, lines)
    missing = [k for k in order if k not in found]
    print(f"書き込み {applied} 件, 既訳のため変更なし {skipped} 件, 原文が見つからない {len(missing)} 件")
    for k in missing[:30]:
        print("  見つからない: " + k)


UNITS = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
         "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"]
TENS = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"]


def number_words():
    words = {}
    for n in range(0, 100):
        if n < 20:
            w = UNITS[n]
        else:
            w = TENS[n // 10] + ("-" + UNITS[n % 10] if n % 10 else "")
        words[w] = str(n)
    for h in range(1, 10):
        words[UNITS[h] + " hundred"] = str(h * 100)
    return words


def cmd_numbers():
    path = os.path.join(TR, "ink_assembled.txt")
    words = number_words()
    lines = read_lines(path)
    n_done = 0
    in_funcs = False
    for i, line in enumerate(lines):
        if line.startswith("# #####"):
            in_funcs = "関数の出力" in line
            continue
        if not in_funcs:
            continue
        p = parse(line)
        if not p or p[1].strip():
            continue
        k = normalize(unescape(p[0])).lower()
        if k in words:
            lines[i] = f"{p[0]}\t{words[k]}\t{p[2]} 下訳"
            n_done += 1
    write_lines(path, lines)
    print(f"数の英語表記 {n_done} 件に数字を入れました")


def main():
    sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
    if len(sys.argv) < 2:
        print(__doc__)
        return
    cmd, args = sys.argv[1], sys.argv[2:]
    if cmd == "stats":
        cmd_stats()
    elif cmd == "export":
        cmd_export(args)
    elif cmd == "apply":
        cmd_apply(args)
    elif cmd == "numbers":
        cmd_numbers()
    else:
        print(__doc__)


if __name__ == "__main__":
    main()
