"""
本当に未訳の行だけを洗い出す。

訳ファイル（translations/*.txt）を TranslationDb.cs と同じ規則で読み込み、
訳が空の行のうち「正規表現ルールや冠詞の外しでも訳せない」ものだけを数える・書き出す。
ink_assembled.txt の「展開」行のように、ルールで訳せるものは数に入れない。

使い方:
  py -3 -I tools/untranslated_report.py                 # ファイルごとの件数
  py -3 -I tools/untranslated_report.py ink_assembled.txt [開始行] [件数]
                                                        # 本当に未訳の行を 行番号<TAB>英語<TAB>メモ で表示
"""
import io
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
TR = os.path.join(HERE, "..", "translations")

WS = re.compile(r"[ \t ]+")
ARTICLE = re.compile(r"^(?:a|an|the|my|your|some)\s+", re.I)
TEMPLATE = re.compile(r"\{(t?)(\d+)\}")
# 翻訳不要とみなす行（デバッグ表示・内部命令など）
SKIP = re.compile(r"^\[|\]$|TICK ?\]|NOPE ?\]|^>>|ICON_BUBBLE|^[A-Z][A-Za-z]+$")


def normalize(s):
    s = s.replace("\r\n", "\n").replace("\r", "\n")
    s = WS.sub(" ", s)
    if "\n" in s:
        s = "\n".join(x.strip() for x in s.split("\n"))
    return s.strip()


def unescape(s):
    return s.replace("\\n", "\n").replace("\\t", "\t").replace("\\\\", "\\")


class Db:
    def __init__(self):
        self.exact = {}
        self.regexes = []

    def load_dir(self, d):
        for fn in sorted((f for f in os.listdir(d) if f.endswith(".txt")), key=str.lower):
            self.load(os.path.join(d, fn))

    def load(self, path):
        with io.open(path, encoding="utf-8-sig") as f:
            for line in f:
                line = line.rstrip("\n")
                if not line or line.startswith("#") or line.startswith("//"):
                    continue
                parts = line.split("\t")
                key = unescape(parts[0])
                val = unescape(parts[1]) if len(parts) > 1 else ""
                if not key.strip():
                    continue
                if key.startswith("r:"):
                    if val:
                        try:
                            self.regexes.append((re.compile(key[2:], re.S), val))
                        except re.error:
                            pass
                    continue
                if key.startswith("name:"):
                    continue
                if val.strip():
                    self.exact[normalize(key)] = val

    def translate(self, key, depth=0, is_part=False):
        if not key or depth > 4:
            return None
        if key in self.exact:
            return self.exact[key]
        if is_part:
            m = ARTICLE.match(key)
            if m and m.end() < len(key) and key[m.end():] in self.exact:
                return self.exact[key[m.end():]]
        if len(key) >= 2 and ((key[0] == '"' and key[-1] == '"') or (key[0] == "“" and key[-1] == "”")):
            inner = self.translate(normalize(key[1:-1]), depth + 1)
            if inner is not None:
                return "「" + inner + "」"
        for rx, tpl in self.regexes:
            m = rx.search(key)
            if not m:
                continue
            failed = [False]

            def rep(r):
                idx = int(r.group(2))
                if idx > (m.re.groups or 0):
                    return r.group(0)
                cap = m.group(idx) or ""
                if not r.group(1):
                    return cap
                nk = normalize(cap)
                if not nk:
                    return cap
                sub = self.translate(nk, depth + 1, True)
                if sub is None:
                    failed[0] = True
                    return cap
                return sub

            out = TEMPLATE.sub(rep, tpl)
            if not failed[0]:
                return out
        # 末尾の句読点だけが違う 1 行（TranslationDb.cs と同じ）
        if not is_part:
            pm = PUNCT.match(key)
            if pm and pm.group(1):
                stem = self.translate(normalize(pm.group(1)), depth + 1, True)
                if stem is not None:
                    return stem.rstrip("。．.！!？?…") + JA_PUNCT.get(pm.group(2), "。")
        return None


PUNCT = re.compile(r"^(.*?)\s*(\.\.\.|…|\?!|!\?|[.?!])$", re.S)
JA_PUNCT = {"...": "……", "…": "……", "?": "？", "!": "！", "?!": "！？", "!?": "！？"}
SPEAKER = re.compile(r"^[A-Z][A-Z_]+:\s*")


def lookup(db, key):
    """実行時と同じく、行頭の「話者: 」を外してから引く。"""
    nk = normalize(key)
    return db.translate(normalize(SPEAKER.sub("", nk, count=1)))


def rows(path):
    with io.open(path, encoding="utf-8-sig") as f:
        for n, line in enumerate(f, 1):
            line = line.rstrip("\n")
            if not line or line.startswith("#") or line.startswith("//"):
                continue
            parts = line.split("\t")
            key = unescape(parts[0])
            if key.startswith("r:") or key.startswith("name:"):
                continue
            val = parts[1] if len(parts) > 1 else ""
            memo = parts[2] if len(parts) > 2 else ""
            yield n, key, val, memo


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    db = Db()
    db.load_dir(TR)
    if len(sys.argv) > 1:
        path = os.path.join(TR, sys.argv[1])
        start = int(sys.argv[2]) if len(sys.argv) > 2 else 1
        count = int(sys.argv[3]) if len(sys.argv) > 3 else 200
        include_fragments = "--fragments" in sys.argv
        out = 0
        for n, key, val, memo in rows(path):
            if n < start or val.strip():
                continue
            if "断片" in memo and not include_fragments:
                continue
            nk = normalize(key)
            if SKIP.search(nk) or lookup(db, key) is not None:
                continue
            print(f"{n}\t{key}\t{memo}")
            out += 1
            if out >= count:
                print(f"# （続きは {n + 1} 行目から）")
                return
        print("# （ここまで）")
        return
    for fn in sorted(f for f in os.listdir(TR) if f.endswith(".txt")):
        total = done = by_rule = frag = left = 0
        for n, key, val, memo in rows(os.path.join(TR, fn)):
            total += 1
            if val.strip():
                done += 1
                continue
            nk = normalize(key)
            if SKIP.search(nk):
                continue
            if lookup(db, key) is not None:
                by_rule += 1
            elif "断片" in memo:
                frag += 1
            else:
                left += 1
        print(f"{fn:24s} 全{total:5d}  訳あり{done:5d}  ルールで訳せる{by_rule:5d}  未訳{left:5d}  未訳の断片{frag:5d}")


if __name__ == "__main__":
    main()
