"""
ink のストーリーデータ (core) から翻訳用の原文一覧 (ink_lines.txt) を作る。

使い方:
  py -3 tools/extract_ink_lines.py <ゲームの Data フォルダ または core.json> <出力ファイル> [既存訳のフォルダ]

- ゲームの Data フォルダを渡した場合は UnityPy で sharedassets*.assets から ink の JSON を取り出す
  （pip install UnityPy が必要）。
- 既存訳のフォルダを渡すと、そこにある *.txt の訳を同じ原文に引き継ぐ（再生成しても訳は消えない）。
- キーはゲームが InkStylingUtility.ProcessText に渡す形に合わせてある:
    台詞 "MOIRA:  text"      -> "text"（話者は # メモ欄へ）
    選択肢 " - text - ICON_x" -> "text"（引用符は外す。表示時に「」で囲まれる）
    "PATH TEXT A / B"        -> "A" と "B"（rules.txt の正規表現で組み立てる）
- 分岐や関数で組み立てられる行の「断片」には # メモ欄に「断片」と付ける。
  断片は単独では表示されないことが多い。組み立て後の文はゲーム中に untranslated.txt に記録される。
"""
import io
import json
import os
import re
import sys

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")

WS = re.compile(r"[ \t\u00a0]+")


def normalize(s):
    s = s.replace("\r\n", "\n").replace("\r", "\n")
    s = WS.sub(" ", s)
    if "\n" in s:
        s = "\n".join(x.strip() for x in s.split("\n"))
    return s.strip()


def escape(s):
    return s.replace("\\", "\\\\").replace("\t", "\\t").replace("\n", "\\n")


def unescape(s):
    out, i = [], 0
    while i < len(s):
        c = s[i]
        if c == "\\" and i + 1 < len(s) and s[i + 1] in "nt\\":
            out.append({"n": "\n", "t": "\t", "\\": "\\"}[s[i + 1]])
            i += 2
            continue
        out.append(c)
        i += 1
    return "".join(out)


def load_ink_json(src):
    if src.lower().endswith(".json"):
        with open(src, encoding="utf-8-sig") as f:
            return json.load(f)
    import UnityPy  # noqa: E402

    for name in sorted(os.listdir(src)):
        if not (name.startswith("sharedassets") and name.endswith(".assets")):
            continue
        env = UnityPy.load(os.path.join(src, name))
        for obj in env.objects:
            if obj.type.name != "TextAsset":
                continue
            data = obj.read()
            raw = data.m_Script
            if isinstance(raw, str):
                raw = raw.encode("utf-8", "surrogateescape")
            if b'"inkVersion"' in raw[:64]:
                print(f"ink JSON: {name} / {data.m_Name} ({len(raw)} bytes)")
                return json.loads(raw.decode("utf-8-sig"))
    raise SystemExit("ink の JSON が見つかりません")


META_CAPS = re.compile(r"[A-Z0-9_ ,/()\-?.]+")
SPEAKER = re.compile(r"^([A-Z][A-Z0-9_]*)\s*:\s*(.*)$", re.S)


def is_meta(s):
    if not s or s.startswith(">>>"):
        return True
    if re.fullmatch(r"\[.*\]", s):
        return True
    if not re.search(r"[A-Za-z]", s):
        return True
    if META_CAPS.fullmatch(s):
        return True
    return False


def strip_quotes(s):
    if len(s) >= 2 and ((s[0] == '"' and s[-1] == '"') or (s[0] == "“" and s[-1] == "”")):
        return s[1:-1].strip()
    return s


def keys_from_string(s):
    """(key, context) のリストを返す。"""
    s = normalize(s)
    if is_meta(s):
        return []
    if s.startswith("PATH TEXT "):
        return [(normalize(p), "経路の選択肢") for p in s[len("PATH TEXT "):].split(" / ") if not is_meta(normalize(p))]
    m = SPEAKER.match(s)
    if m:
        body = normalize(m.group(2))
        return [] if is_meta(body) else [(body, m.group(1))]
    if s.startswith(":"):
        body = normalize(s[1:])
        return [] if is_meta(body) else [(body, "台詞（話者は変数）")]
    if " - " in f" {s} ":
        out = []
        for part in f" {s} ".split(" - "):
            p = strip_quotes(normalize(part))
            if p.startswith("ICON_") or is_meta(p) or p.endswith("/ REST"):
                continue
            out.append((p, "選択肢"))
        return out
    return [(s, "")]


def classify_next(nxt):
    if nxt is None:
        return "end"
    if nxt == "\n" or nxt == "/str":
        return "line"
    if isinstance(nxt, dict) and "#" in nxt:
        return "line"
    return "frag"


def walk(node, knot, out):
    if isinstance(node, list):
        named = node[-1] if node and isinstance(node[-1], dict) and not any(k in node[-1] for k in ("->", "f()", "VAR?", "*", "#", "->t->", "CNT?", "list", "temp=", "VAR=", "^->", "x()")) else None
        items = node[:-1] if named is not None else node
        for i, c in enumerate(items):
            if isinstance(c, str) and c.startswith("^"):
                nxt = items[i + 1] if i + 1 < len(items) else None
                kind = classify_next(nxt)
                for key, ctx in keys_from_string(c[1:]):
                    out.append((key, ctx, knot, kind))
            elif isinstance(c, (list, dict)):
                walk(c, knot, out)
        if named:
            for k, v in named.items():
                if k in ("#f", "#n"):
                    continue
                walk(v, knot, out)
    elif isinstance(node, dict):
        for k, v in node.items():
            if k in ("#f", "#n"):
                continue
            if isinstance(v, (list, dict)):
                walk(v, knot, out)


def load_existing(folder):
    tr = {}
    if not folder or not os.path.isdir(folder):
        return tr
    for root, _, files in os.walk(folder):
        for fn in sorted(files):
            if not fn.endswith(".txt"):
                continue
            with open(os.path.join(root, fn), encoding="utf-8-sig") as f:
                for line in f:
                    line = line.rstrip("\n")
                    if not line or line.startswith("#") or line.startswith("//"):
                        continue
                    parts = line.split("\t")
                    if len(parts) < 2 or parts[0].startswith(("r:", "name:")):
                        continue
                    val = unescape(parts[1])
                    if val.strip():
                        tr[normalize(unescape(parts[0]))] = val
    return tr


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        sys.exit(1)
    src, dst = sys.argv[1], sys.argv[2]
    existing = load_existing(sys.argv[3] if len(sys.argv) > 3 else None)

    story = load_ink_json(src)
    entries = []
    root = story["root"]
    named = root[-1] if isinstance(root[-1], dict) else {}
    walk(root[:-1] if named else root, "(root)", entries)
    for knot, content in named.items():
        if knot in ("#f", "#n", "global decl"):
            continue
        walk(content, knot, entries)

    seen = {}
    order = []
    for key, ctx, knot, kind in entries:
        if key in seen:
            # 一度でも「行」として現れたら断片扱いを外す
            if kind != "frag":
                seen[key]["frag"] = False
            continue
        seen[key] = {"ctx": ctx, "knot": knot, "frag": kind == "frag"}
        order.append(key)

    translated = 0
    with open(dst, "w", encoding="utf-8", newline="\n") as f:
        f.write("# A Highland Song 日本語化: ink の原文一覧（tools/extract_ink_lines.py で生成）\n")
        f.write("# 形式: 英語<TAB>日本語<TAB># メモ   訳が空の行は未訳として無視されます。\n")
        f.write("# 日本語の文節の区切りを指定したいときは、訳の中に半角スペースを入れてください（表示では詰まります）。\n")
        f.write("# _斜体_ と §色§ の記号は訳文にも残してください。\n")
        current = None
        for key in order:
            info = seen[key]
            if info["knot"] != current:
                current = info["knot"]
                f.write(f"\n# ===== {current} =====\n")
            memo = info["ctx"]
            if info["frag"]:
                memo = (memo + " 断片").strip()
            val = existing.get(key, "")
            if val:
                translated += 1
            f.write(f"{escape(key)}\t{escape(val)}\t# {memo}\n".replace("\t# \n", "\t#\n"))
    print(f"{len(order)} 件を書き出しました（うち訳あり {translated} 件）: {dst}")


if __name__ == "__main__":
    main()
