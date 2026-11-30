"""
ink の分岐・シャッフル・選択肢・関数で「組み立てられた後」の文を列挙して、翻訳用ファイルを作る。

使い方:
  py -3 tools/enumerate_ink_lines.py <ゲームの Data フォルダ または core.json> <出力ファイル> [既存訳のフォルダ] [--keys-out keys.tsv]

仕組み:
  ink のコンパイル済み JSON を「記号的に」実行する。条件分岐・シャッフル・選択肢はすべての枝をたどり、
  変数の値や（文字を出力する）関数の呼び出しは {名前} という穴（プレースホルダー）として残す。
  1 行がそろったら、ゲームと同じ規則で ProcessText に渡る形（話者名を外した本文など）に変換する。

出力:
  - 穴のない完成文 … そのまま辞書のキーにする（英語<TAB>訳<TAB># メモ）
  - 穴のある文     … 正規表現ルールの雛形 r:^...(.+?)...$ にする。訳では {1}（そのまま）/{t1}（辞書で訳す）を使う
  - 文字を出力する関数の出力 … {tN} で引くための部品として列挙する
  1 つの文字列だけでできた行は ink_lines.txt に載っているので、ここには出さない。
"""
import io
import json
import os
import re
import sys
from collections import OrderedDict, defaultdict

sys.setrecursionlimit(10000)

# ---------------------------------------------------------------- JSON -> コンテナ


class Container:
    __slots__ = ("content", "named", "name", "parent", "index_in_parent", "knot", "uid", "is_seq", "last_cond_idx", "path")

    def __init__(self):
        self.content = []
        self.named = {}
        self.name = None
        self.parent = None
        self.index_in_parent = None
        self.knot = None
        self.uid = 0
        self.is_seq = False
        self.last_cond_idx = -1
        self.path = ""


_uid = [0]


def build(arr, parent, name, index_in_parent, knot, path):
    c = Container()
    _uid[0] += 1
    c.uid = _uid[0]
    c.parent = parent
    c.name = name
    c.index_in_parent = index_in_parent
    c.knot = knot
    c.path = path
    term = arr[-1] if arr else None
    elems = arr[:-1] if arr else []
    if isinstance(term, dict) and "#n" in term:
        c.name = term["#n"]
    for i, e in enumerate(elems):
        if isinstance(e, list):
            sub = build(e, c, None, i, knot, f"{path}.{i}")
            c.content.append(sub)
            if sub.name:
                c.named[sub.name] = sub
        else:
            c.content.append(e)
    if isinstance(term, dict):
        for k, v in term.items():
            if k in ("#f", "#n"):
                continue
            if isinstance(v, list):
                child_knot = knot if knot is not None else k
                c.named[k] = build(v, c, k, None, child_knot, f"{path}.{k}" if path else k)
    # シャッフル・シーケンスの容器（ev visit ... seq /ev で始まる）
    head = [x for x in c.content[:8] if isinstance(x, str)]
    if "visit" in head and "seq" in head:
        c.is_seq = True
    for i, e in enumerate(c.content):
        if isinstance(e, dict) and "->" in e and e.get("c"):
            c.last_cond_idx = i
    return c


def resolve(container, path):
    """ink のパスを (container, index) に解決する。失敗したら None。"""
    if path.startswith("."):
        comps = path[1:].split(".")
        if comps and comps[0] == "^":
            comps = comps[1:]
        cur = container
    else:
        comps = path.split(".")
        cur = ROOT
    idx = None
    for n, comp in enumerate(comps):
        if cur is None:
            return None
        if comp == "^":
            cur = cur.parent
            continue
        if comp.isdigit():
            i = int(comp)
            if i >= len(cur.content):
                return (cur, i)
            target = cur.content[i]
            if isinstance(target, Container):
                cur = target
                continue
            if n == len(comps) - 1:
                return (cur, i)
            return None
        nxt = cur.named.get(comp)
        if nxt is None:
            return None
        cur = nxt
    return (cur, 0)


# ---------------------------------------------------------------- 文字を出力する関数か


def has_text_output(c, seen):
    if c.uid in seen:
        return False
    seen.add(c.uid)
    mode_str = 0
    for e in c.content:
        if e == "str":
            mode_str += 1
        elif e == "/str":
            mode_str -= 1
        elif isinstance(e, str) and e.startswith("^") and mode_str == 0 and e[1:].strip():
            return True
        elif isinstance(e, Container):
            if has_text_output(e, seen):
                return True
    for k, v in c.named.items():
        if v.index_in_parent is None and has_text_output(v, seen):
            return True
    return False


# ---------------------------------------------------------------- 記号実行

BINARY = {"+", "-", "/", "*", "%", "==", ">", "<", ">=", "<=", "!=", "&&", "||", "MIN", "MAX", "POW", "?", "!?", "^", "L^",
          "listInt", "rnd"}
UNARY = {"!", "_", "INT", "FLOAT", "FLOOR", "CEILING", "LIST_COUNT", "LIST_MIN", "LIST_MAX", "LIST_ALL", "LIST_INVERT",
         "LIST_RANDOM", "LIST_VALUE", "lrnd", "seq", "readc", "srnd"}
PUSH0 = {"visit", "turn", "turns", "choiceCnt", "void"}


class Line:
    __slots__ = ("segs", "pieces", "origin", "kind")

    def __init__(self, segs, pieces, origin, kind):
        self.segs = segs
        self.pieces = pieces
        self.origin = origin
        self.kind = kind


def seg_append(segs, item):
    """segs は ("text" | ("P", name)) のタプル。隣り合う文字列は結合する。"""
    if isinstance(item, str):
        if not item:
            return segs
        if segs and isinstance(segs[-1], str):
            return segs[:-1] + (segs[-1] + item,)
        return segs + (item,)
    return segs + (item,)


def seg_extend(segs, items):
    for it in items:
        segs = seg_append(segs, it)
    return segs


def segs_empty(segs):
    return all(isinstance(s, str) and not s.strip() for s in segs)


MAX_STEPS_PER_ROOT = 4000000
MAX_LINES_PER_ORIGIN = 1500
MAX_CROSS = 3


def run(root_container, mode, emit, text_funcs):
    """root_container から全ての枝を実行する。mode = "knot" | "func"。"""
    # 状態: (container, index, line, pieces, origin, pending_nl, eval_mode, strbufs, stack, temps, frames, cross, thread_next)
    start = (root_container, 0, (), 0, None, False, False, (), (), (), (), 0, False)
    work = [start]
    visited = set()
    steps = 0
    per_origin = defaultdict(int)

    default_kind = "func" if mode == "func" else "line"

    emitted = set()

    def flush(line, pieces, origin, kind=None):
        kind = kind or default_kind
        if line and not segs_empty(line):
            key = (origin, line, kind)
            if key in emitted:
                return
            emitted.add(key)
            if per_origin[origin] < MAX_LINES_PER_ORIGIN:
                per_origin[origin] += 1
                emit(Line(line, pieces, origin, kind))
            else:
                CAPPED.add(origin)

    def add_text_st(item, line, pieces, origin, pend, strbufs, c, i):
        """文字列またはプレースホルダーを現在の出力先へ追加し、更新後の値を返す。"""
        if strbufs:
            top = seg_append(strbufs[-1], item)
            return line, pieces, origin, pend, strbufs[:-1] + (top,)
        if pend and not segs_empty(line):
            flush(line, pieces, origin)
            line, pieces, origin = (), 0, None
        pend = False
        if origin is None and (not isinstance(item, str) or item.strip()):
            origin = (c.knot, c.path, i)
        line = seg_append(line, item)
        return line, pieces + 1, origin, pend, strbufs

    while work:
        st = work.pop()
        c, i, line, pieces, origin, pend, evm, strbufs, stack, temps, frames, cross, thread_next = st
        while True:
            steps += 1
            if steps > MAX_STEPS_PER_ROOT:
                STEP_CAPPED.append(root_container.path or "(root)")
                return steps
            key = (c.uid, i, line, pend, evm, strbufs, stack[-6:], temps, frames, thread_next)
            if key in visited:
                break
            visited.add(key)

            # コンテナの終わり → 親へ
            if i >= len(c.content):
                p = c.parent
                if p is not None and c.index_in_parent is not None:
                    c, i = p, c.index_in_parent + 1
                    continue
                flush(line, pieces, origin)
                break
            e = c.content[i]

            if isinstance(e, Container):
                c, i = e, 0
                continue

            if isinstance(e, str):
                if e.startswith("^"):
                    if evm and not strbufs:
                        stack = stack + (("S", (e[1:],)),)
                    else:
                        line, pieces, origin, pend, strbufs = add_text_st(e[1:], line, pieces, origin, pend, strbufs, c, i)
                    i += 1
                    continue
                if e == "\n":
                    if not strbufs:
                        if not segs_empty(line):
                            pend = True
                        else:
                            line, pieces, origin = (), 0, None
                    i += 1
                    continue
                if e == "<>":
                    pend = False
                    i += 1
                    continue
                if e == "ev":
                    evm = True
                elif e == "/ev":
                    evm = False
                elif e == "str":
                    strbufs = strbufs + ((),)
                elif e == "/str":
                    if strbufs:
                        s = strbufs[-1]
                        strbufs = strbufs[:-1]
                        stack = stack + (("S", s),)
                elif e == "out":
                    v = stack[-1] if stack else ("?", "?")
                    stack = stack[:-1]
                    out_items = []
                    if v[0] == "S":
                        out_items = list(v[1])
                    elif v[0] == "L":
                        out_items = [str(v[1])]
                    elif v[0] == "V":
                        out_items = [("P", v[1])]
                    elif v[0] == "R":
                        if v[1] not in text_funcs:
                            out_items = [("P", v[1] + "()")]
                    elif v[0] == "X":
                        out_items = [("P", v[1] + "()")]
                    elif v[0] == "VOID":
                        out_items = []
                    else:
                        out_items = [("P", "値")]
                    for it in out_items:
                        line, pieces, origin, pend, strbufs = add_text_st(it, line, pieces, origin, pend, strbufs, c, i)
                elif e == "pop":
                    stack = stack[:-1]
                elif e == "du":
                    stack = stack + (stack[-1] if stack else ("?", "?"),)
                elif e in BINARY:
                    a = stack[-2:] if len(stack) >= 2 else ()
                    tag = ("C", "seqcmp") if (len(a) == 2 and e == "==" and (a[0][0] == "Q" or a[1][0] == "Q")) else ("C", e)
                    stack = stack[:-2] + (tag,)
                elif e in UNARY:
                    v = stack[-1] if stack else ("?", "?")
                    stack = stack[:-1] + ((("Q", "seq") if e == "seq" else ("C", e)),)
                elif e in PUSH0:
                    stack = stack + ((("VOID", "") if e == "void" else ("C", e)),)
                elif e == "range":
                    stack = stack[:-3] + (("C", "range"),)
                elif e == "thread":
                    thread_next = True
                elif e in ("done", "end"):
                    flush(line, pieces, origin)
                    break
                elif e == "->->":
                    if frames:
                        fc, fi = frames[-1]
                        frames = frames[:-1]
                        c, i = fc, fi
                        continue
                    flush(line, pieces, origin)
                    break
                elif e == "~ret":
                    if mode == "func" and not frames:
                        flush(line, pieces, origin)
                        break
                    if frames:
                        fc, fi = frames[-1]
                        frames = frames[:-1]
                        c, i = fc, fi
                        continue
                    flush(line, pieces, origin)
                    break
                # その他の命令（nop など）は無視
                i += 1
                continue

            if isinstance(e, (int, float)) and not isinstance(e, bool):
                stack = stack + (("L", e),)
                i += 1
                continue
            if isinstance(e, bool):
                stack = stack + (("L", "true" if e else "false"),)
                i += 1
                continue
            if e is None:
                i += 1
                continue

            if isinstance(e, dict):
                if "^->" in e:
                    stack = stack + (("D", e["^->"], c.uid),)
                    i += 1
                    continue
                if "VAR?" in e:
                    sv = [t for t in temps if t[0] == "S" and t[1] == e["VAR?"]]
                    stack = stack + ((("S", sv[-1][2]) if sv else ("V", e["VAR?"])),)
                    i += 1
                    continue
                if "CNT?" in e:
                    stack = stack + (("C", "cnt"),)
                    i += 1
                    continue
                if "temp=" in e or "VAR=" in e:
                    v = stack[-1] if stack else ("?", "?")
                    stack = stack[:-1]
                    vname = e.get("temp=", e.get("VAR="))
                    rest = tuple(t for t in temps if t[1] != vname)
                    if v[0] == "D":
                        temps = rest + (("D", vname, v[1], v[2]),)
                    elif v[0] == "S" and len(v[1]) <= 12:
                        # 文字列を入れた変数は中身を覚えておく（あとで {変数} として出力されたら展開する）
                        temps = rest + (("S", vname, v[1]),)
                    else:
                        temps = rest
                    i += 1
                    continue
                if "list" in e:
                    stack = stack + (("C", "list"),)
                    i += 1
                    continue
                if "x()" in e:
                    n = e.get("exArgs", 0)
                    stack = stack[:-n] if n else stack
                    stack = stack + (("X", e["x()"]),)
                    i += 1
                    continue
                if "#" in e:
                    i += 1
                    continue
                if "f()" in e:
                    fname = e["f()"].split(".")[0]
                    if not fname:
                        ft = resolve(c, e["f()"])
                        fname = ft[0].knot if ft else "?"
                    n_args = ARITY.get(fname, 0)
                    if n_args:
                        stack = stack[:-n_args] if len(stack) >= n_args else ()
                    if fname in text_funcs:
                        line, pieces, origin, pend, strbufs = add_text_st(("P", fname + "()"), line, pieces, origin, pend, strbufs, c, i)
                        stack = stack + (("VOID", ""),)
                    else:
                        stack = stack + (("R", fname),)
                    i += 1
                    continue
                if "*" in e:
                    flg = e.get("flg", 0)
                    cond = start_s = only_s = None
                    if flg & 1:
                        stack = stack[:-1]
                    if flg & 4:
                        only_s = stack[-1] if stack else None
                        stack = stack[:-1]
                    if flg & 2:
                        start_s = stack[-1] if stack else None
                        stack = stack[:-1]
                    text = ()
                    for v in (start_s, only_s):
                        if v and v[0] == "S":
                            text = seg_extend(text, v[1])
                    if not (flg & 8):
                        flush(text, 2, (c.knot, c.path, i), "choice")
                    flush(line, pieces, origin)
                    target = resolve(c, e["*"])
                    if target:
                        work.append((target[0], target[1], (), 0, None, False, False, (), (), temps, frames, 0, False))
                    line, pieces, origin, pend = (), 0, None, False
                    i += 1
                    continue
                if "->t->" in e:
                    if segs_empty(line) or pend:
                        if pend:
                            flush(line, pieces, origin)
                            line, pieces, origin, pend = (), 0, None, False
                        i += 1
                        continue
                    target = None if e.get("var") else resolve(c, e["->t->"])
                    if target and cross < MAX_CROSS:
                        frames = frames + ((c, i + 1),)
                        cross += 1
                        c, i = target
                        continue
                    flush(line, pieces, origin)
                    break
                if "->" in e:
                    if e.get("var"):
                        tv = [t for t in temps if t[0] == "D" and t[1] == e["->"]]
                        if not tv:
                            flush(line, pieces, origin)
                            break
                        src = UID_MAP.get(tv[-1][3])
                        target = resolve(src if src else ROOT, tv[-1][2])
                    else:
                        target = resolve(c, e["->"])
                    if target is None:
                        flush(line, pieces, origin)
                        break
                    if thread_next:
                        # スレッド: 合流先の中身は別の枝として、元の流れはそのまま進む。
                        # 引数（計算用スタックの中身）は合流先の先頭の temp= で受け取られる
                        work.append((target[0], target[1], (), 0, None, False, False, (), stack[-6:], temps, frames, 0, False))
                        stack = ()
                        thread_next = False
                        i += 1
                        continue
                    if e.get("c"):
                        stack = stack[:-1]
                        exhaustive = c.is_seq and i == c.last_cond_idx
                        if not exhaustive:
                            work.append((c, i + 1, line, pieces, origin, pend, evm, strbufs, stack, temps, frames, cross, False))
                    tc, ti = target
                    if tc.knot != c.knot and not e.get("var"):
                        # 別のノットへ: 行の途中でなく、引数も渡していなければ、そのノットは別途列挙されるので打ち切る
                        carries_args = any(v[0] in ("S", "D") for v in stack)
                        if cross >= MAX_CROSS or ((segs_empty(line) or pend) and not carries_args):
                            flush(line, pieces, origin)
                            break
                        if pend or segs_empty(line):
                            flush(line, pieces, origin)
                            line, pieces, origin, pend = (), 0, None, False
                        cross += 1
                    c, i = tc, ti
                    continue
                i += 1
                continue
            i += 1
    return steps


# ---------------------------------------------------------------- 行 → ProcessText に渡るキー

WS = re.compile(r"[ \t\u00a0]+")
SPEAKER = re.compile(r"^([A-Z][A-Z0-9_]*(?: [A-Z0-9_]+)*)\s*:\s*")
CAPS = re.compile(r"[A-Z0-9_ ,/()\-?.]+")


def norm_segs(segs):
    out = []
    for s in segs:
        if isinstance(s, str):
            out.append(WS.sub(" ", s))
        else:
            out.append(s)
    # 前後の空白を削る
    while out and isinstance(out[0], str) and not out[0].strip():
        out.pop(0)
    while out and isinstance(out[-1], str) and not out[-1].strip():
        out.pop()
    if out and isinstance(out[0], str):
        out[0] = out[0].lstrip()
    if out and isinstance(out[-1], str):
        out[-1] = out[-1].rstrip()
    return tuple(out)


def split_segs(segs, sep):
    """文字列部分にある sep で分割する。"""
    parts = [[]]
    for s in segs:
        if isinstance(s, str):
            pieces = s.split(sep)
            for k, p in enumerate(pieces):
                if k > 0:
                    parts.append([])
                if p:
                    parts[-1].append(p)
        else:
            parts[-1].append(s)
    return [norm_segs(tuple(p)) for p in parts]


def seg_text(segs):
    return "".join(s if isinstance(s, str) else "{" + s[1] + "}" for s in segs)


def literal_letters(segs):
    return sum(len(re.findall(r"[A-Za-z]", s)) for s in segs if isinstance(s, str))


def is_meta_segs(segs):
    t = seg_text(segs).strip()
    if not t or t.startswith(">") or re.fullmatch(r"\[.*\]", t):
        return True
    lit = "".join(s for s in segs if isinstance(s, str))
    if not re.search(r"[A-Za-z]", lit) and not any(not isinstance(s, str) for s in segs):
        return True
    if all(isinstance(s, str) for s in segs) and CAPS.fullmatch(t):
        return True
    return False


def strip_brackets(segs):
    out, inside = [], False
    for s in segs:
        if not isinstance(s, str):
            if not inside:
                out.append(s)
            continue
        buf = []
        for ch in s:
            if ch == "[":
                inside = True
                continue
            if ch == "]":
                inside = False
                continue
            if not inside:
                buf.append(ch)
        if buf:
            out.append("".join(buf))
    return norm_segs(tuple(out))


def strip_quotes(segs):
    if segs and isinstance(segs[0], str) and isinstance(segs[-1], str):
        a, b = segs[0], segs[-1]
        if (a.startswith('"') and b.endswith('"')) or (a.startswith("“") and b.endswith("”")):
            if len(segs) == 1:
                return norm_segs((a[1:-1],))
            return norm_segs((a[1:],) + segs[1:-1] + (b[:-1],))
    return segs


# 引数を評価しないために生じる、実際には出ない冠詞の重なり（my a ..., the an ...）
ARTICLE_CLASH = re.compile(r"\b(?:my|the|a|an|your)\s+(?:a|an|the|my)\s", re.I)

PROGRESS = re.compile(r"^>>>\s*(?:START\s+|END\s+)?PROGRESS\s*:?\s*")


def keys_for_line(line):
    """1 行（または選択肢の文）から、ProcessText に渡る形のキー（segs, メモ）を作る。"""
    segs = norm_segs(line.segs)
    if not segs:
        return []
    if line.kind == "choice":
        t = seg_text(segs)
        if ":" in "".join(s for s in segs if isinstance(s, str)):
            # 台詞の選択肢: ":" より後ろ（表示時は「」で囲まれる）
            out, found = [], False
            for s in segs:
                if found:
                    out.append(s)
                elif isinstance(s, str) and ":" in s:
                    found = True
                    out.append(s.split(":", 1)[1])
            body = norm_segs(tuple(out))
            return [(strip_brackets(body), "選択肢（台詞）")] if not is_meta_segs(body) else []
        if t.lstrip().startswith("EXIT "):
            return []
        if t.lstrip().startswith("PATH TEXT "):
            rest = norm_segs((segs[0].lstrip()[len("PATH TEXT "):],) + segs[1:]) if isinstance(segs[0], str) else segs
            return [(strip_brackets(p), "経路の選択肢") for p in split_segs(rest, " / ") if p and not is_meta_segs(p)]
        parts = split_segs(segs, " - ")
        res = []
        for k, p in enumerate(parts):
            pt = seg_text(p)
            if not p or pt.startswith("ICON_") or pt.endswith("/ REST") or is_meta_segs(p):
                continue
            # 先頭の「小道具名 - 」（変数や大文字の識別子）は表示されない
            if k == 0 and len(parts) > 1 and (all(not isinstance(s, str) or CAPS.fullmatch(s.strip() or "X") for s in p)):
                continue
            res.append((strip_quotes(strip_brackets(p)), "選択肢"))
        return res
    t = seg_text(segs)
    if t.startswith(">"):
        m = PROGRESS.match(t) if isinstance(segs[0], str) else None
        if m and isinstance(segs[0], str):
            body = norm_segs((segs[0][m.end():],) + segs[1:])
            return [(body, "進行バナー")] if body and not is_meta_segs(body) else []
        return []
    if is_meta_segs(segs):
        return []
    speaker = None
    if isinstance(segs[0], str):
        m = SPEAKER.match(segs[0])
        if m:
            speaker = m.group(1)
            segs = norm_segs((segs[0][m.end():],) + segs[1:])
        elif segs[0].startswith(":"):
            speaker = "(話者は変数)"
            segs = norm_segs((segs[0][1:],) + segs[1:])
    elif len(segs) > 1 and isinstance(segs[1], str) and segs[1].lstrip().startswith(":"):
        speaker = "{" + segs[0][1] + "}"
        segs = norm_segs((segs[1].lstrip()[1:],) + segs[2:])
    if not segs or is_meta_segs(segs):
        return []
    memo = speaker or ""
    if line.kind == "func":
        memo = "関数の出力"
    return [(segs, memo)]


def escape_net(s):
    return re.sub(r"([\\.^$|?*+()\[\]{}])", r"\\\1", s)


def to_regex(segs):
    parts, caps = [], []
    for s in segs:
        if isinstance(s, str):
            parts.append(escape_net(s))
        else:
            parts.append("(.+?)")
            caps.append(s[1])
    pat = "^" + "".join(parts) + "$"
    # 空白に挟まれた穴は、中身が空（関数が何も出力しない）でも一致するようにする
    pat = pat.replace(" (.+?) ", " (?:(.+?) )?")
    # 穴の直後に空白なしで単語が続く（"something {whatIs()}else"）なら、関数の出力は「語＋空白」か空。
    # 空のときも一致するようにする
    pat = re.sub(r" \(\.\+\?\)(?=[A-Za-z])", " (?:(.+?) )?", pat)
    return pat, caps


# ---------------------------------------------------------------- 入出力


def normalize(s):
    s = s.replace("\r\n", "\n").replace("\r", "\n")
    s = WS.sub(" ", s)
    return s.strip()


def escape(s):
    return s.replace("\\", "\\\\").replace("\t", "\\t").replace("\n", "\\n")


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


def load_translations(folder):
    """既存の訳（キー → 訳）と、ink_lines.txt に載っている単一文字列のキー一覧。"""
    tr, single = {}, set()
    if not folder or not os.path.isdir(folder):
        return tr, single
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
                    k = unescape(parts[0])
                    if not k.startswith(("r:", "name:")):
                        k = normalize(k)
                    if fn == "ink_lines.txt":
                        single.add(k)
                    if len(parts) > 1 and unescape(parts[1]).strip():
                        tr[k] = unescape(parts[1])
    return tr, single


def load_story(src):
    if src.lower().endswith(".json"):
        with open(src, encoding="utf-8-sig") as f:
            return json.load(f)
    import UnityPy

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
                return json.loads(raw.decode("utf-8-sig"))
    raise SystemExit("ink の JSON が見つかりません")


ROOT = None
UID_MAP = {}
STEP_CAPPED = []
CAPPED = set()
ARITY = {}


def arity_of(cn):
    """関数の引数の数 = 先頭に並ぶ temp= の数（引数は逆順に受け取られる）。"""
    n = 0
    for x in cn.content:
        if isinstance(x, dict) and "temp=" in x:
            n += 1
            continue
        if n == 0 and isinstance(x, Container):
            return arity_of(x)
        break
    return n


def main():
    global ROOT
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    keys_out = None
    if "--keys-out" in sys.argv:
        keys_out = sys.argv[sys.argv.index("--keys-out") + 1]
        args = [a for a in args if a != keys_out]
    if len(args) < 2:
        print(__doc__)
        sys.exit(1)
    src, dst = args[0], args[1]
    existing, single_keys = load_translations(args[2] if len(args) > 2 else None)

    story = load_story(src)
    ROOT = build(story["root"], None, None, None, None, "")
    # ROOT 直下の名前付き要素がノット。knot 名を設定し直す
    for k, v in ROOT.named.items():
        def set_knot(cn, name):
            cn.knot = name
            for x in cn.content:
                if isinstance(x, Container):
                    set_knot(x, name)
            for nm, x in cn.named.items():
                if x.index_in_parent is None:
                    set_knot(x, name)
        set_knot(v, k)

    def index(cn):
        UID_MAP[cn.uid] = cn
        for x in cn.content:
            if isinstance(x, Container):
                index(x)
        for x in cn.named.values():
            if x.index_in_parent is None:
                index(x)
    index(ROOT)

    knots = [k for k in ROOT.named if k not in ("global decl",)]
    for k in knots:
        ARITY[k] = arity_of(ROOT.named[k])
    text_funcs = set(k for k in knots if has_text_output(ROOT.named[k], set()))
    # 実際に式の中から呼ばれている関数だけを「関数」とみなす
    called = set()

    def scan_calls(cn):
        for x in cn.content:
            if isinstance(x, dict) and "f()" in x:
                nm = x["f()"].split(".")[0]
                if not nm:
                    ft = resolve(cn, x["f()"])
                    nm = ft[0].knot if ft else ""
                if nm:
                    called.add(nm)
            elif isinstance(x, Container):
                scan_calls(x)
        for x in cn.named.values():
            if x.index_in_parent is None:
                scan_calls(x)
    scan_calls(ROOT)
    text_funcs &= called

    lines = []
    total_steps = 0
    for k in knots:
        mode = "func" if k in called else "knot"
        total_steps += run(ROOT.named[k], mode, lines.append, text_funcs)
    total_steps += run(ROOT, "knot", lines.append, text_funcs)
    # ノットの中の名前付きコンテナ（ステッチや C# から直接呼ばれる場所）も起点にする
    structural = re.compile(r"^(c-\d+|g-\d+|s\d*|b|\$r\d*)$")
    extra = 0
    for k in knots:
        if k in called:
            continue
        stack_c = [ROOT.named[k]]
        while stack_c:
            cn = stack_c.pop()
            for nm, x in cn.named.items():
                if x.index_in_parent is None and not structural.match(nm):
                    total_steps += run(x, "knot", lines.append, text_funcs)
                    extra += 1
                stack_c.append(x)
            for x in cn.content:
                if isinstance(x, Container):
                    stack_c.append(x)
    print(f"追加の起点（ステッチなど）: {extra} 個")
    if STEP_CAPPED:
        print(f"ステップ数の上限で打ち切った起点 {len(STEP_CAPPED)} 個: " + ", ".join(STEP_CAPPED[:20]))
    if CAPPED:
        print(f"行数の上限で打ち切った開始位置 {len(CAPPED)} 個")
    print(f"記号実行: ノット {len(knots)} 個, 文字を出す関数 {len(text_funcs)} 個, {total_steps} ステップ, 行 {len(lines)} 本")

    # 関数の出力（func モードの行）を関数ごとに集める
    func_lines = defaultdict(list)
    for ln in lines:
        if ln.kind == "func" and ln.origin:
            # 前後の空白は残す（文に埋め込まれたとき "Sharpstone ?" のように空白が効く）
            segs = tuple(WS.sub(" ", x) if isinstance(x, str) else x for x in ln.segs)
            if segs and not segs_empty(segs):
                func_lines[ln.origin[0]].append(segs)

    expand_cache = {}

    def expand_func(fn, depth=0):
        """関数の出力を、入れ子の関数も展開した完成文の集合にする。展開できなければ None。"""
        if fn in expand_cache:
            return expand_cache[fn]
        expand_cache[fn] = None  # 再帰防止
        if depth > 4 or fn not in func_lines:
            return None
        out = set()
        for segs in func_lines[fn]:
            vs = expand_segs(segs, depth + 1, final=False)
            if vs is None:
                continue  # 変数を含む出力などは展開できないので除く（部分的な一覧になる）
            out |= vs
            if len(out) > 1500:
                return None
        expand_cache[fn] = out
        return out

    def expand_segs(segs, depth=0, limit=1500, final=True):
        results = {""}
        for sgm in segs:
            if isinstance(sgm, str):
                results = {r + sgm for r in results}
                continue
            name = sgm[1]
            if not name.endswith("()"):
                return None
            vs = expand_func(name[:-2], depth)
            if not vs:
                return None
            results = {r + v for r in results for v in vs}
            if len(results) > limit:
                return None
        if not final:
            return {WS.sub(" ", r) for r in results}
        return {normalize(r) for r in results}

    # キーへ変換して集約
    exact = OrderedDict()   # key -> (memo, knot, origin)
    regex = OrderedDict()   # pattern -> (caps, memo, knot, sample)
    regex_generic = OrderedDict()  # 固定の文字が少ないルール
    used_funcs = set()
    skipped_generic = 0
    skipped_samples = defaultdict(int)
    expanded_lines = 0
    for ln in lines:
        if ln.kind == "line" and ln.pieces <= 1:
            continue  # 1 つの文字列だけの行（ink_lines.txt にある）
        for segs, memo in keys_for_line(ln):
            if not segs:
                continue
            knot = ln.origin[0] if ln.origin else "?"
            if all(isinstance(s, str) for s in segs):
                key = normalize("".join(segs))
                if key in single_keys or key in exact:
                    continue
                exact[key] = (memo, knot, ln.origin)
                continue
            if literal_letters(segs) < 4:
                # 穴だらけで正規表現にすると何にでも一致してしまう行は、関数の出力を展開して完成文にする
                vs = expand_segs(segs, limit=300)
                if vs is None:
                    lit = "".join(x for x in segs if isinstance(x, str))
                    if not lit.strip(" .,!?…'\""):
                        # 穴だけの行（小道具名の変数など）は表示されないか、部品の訳で足りる
                        skipped_generic += 1
                        skipped_samples[seg_text(segs)] += 1
                        continue
                    # 穴が多い文: {tN} が辞書に載っている部品のときだけ一致するルールとして出す
                    pat, caps = to_regex(segs)
                    if pat not in regex_generic and pat not in regex:
                        for cp in caps:
                            if cp.endswith("()"):
                                used_funcs.add(cp[:-2])
                        regex_generic[pat] = (caps, memo, knot, seg_text(segs))
                    continue
                expanded_lines += 1
                for key in sorted(vs):
                    if ARTICLE_CLASH.search(key):
                        continue  # 実際には出ない冠詞の重なり
                    if key and key not in single_keys and key not in exact and re.search(r"[A-Za-z]", key) and not is_meta_segs((key,)):
                        exact[key] = ((memo + " 展開").strip(), knot, ln.origin)
                continue
            pat, caps = to_regex(segs)
            if pat in regex:
                continue
            for cp in caps:
                if cp.endswith("()"):
                    used_funcs.add(cp[:-2])
            regex[pat] = (caps, memo, knot, seg_text(segs))

    # 関数の出力（{tN} で引く部品）: 正規表現で使われる関数の出力を展開して列挙
    func_out = OrderedDict()
    unexpandable = []
    for fn in sorted(f for f in used_funcs if f):
        vs = expand_func(fn)
        if vs is None:
            unexpandable.append(fn)
            continue
        for key in sorted({normalize(v) for v in vs}):
            # 引数を評価しないために生じる、実際には出ない冠詞の重なり（my a ..., the an ...）は除く
            if ARTICLE_CLASH.search(key):
                continue
            if key and re.search(r"[A-Za-z]", key) and key not in func_out and not is_meta_segs((key,)):
                func_out[key] = fn
    # 関数の出力と同じ完成文は、関数の出力の欄だけに載せる
    for key in list(exact):
        if key in func_out:
            del exact[key]
    for dbg in [a.split("=", 1)[1] for a in sys.argv if a.startswith("--debug-grep=")]:
        for ln in lines:
            t = seg_text(ln.segs)
            if dbg in t:
                print(f"  [{ln.kind}] pieces={ln.pieces} origin={ln.origin} {t!r}")
    for dbg in [a.split("=", 1)[1] for a in sys.argv if a.startswith("--debug-func=")]:
        print(f"--- {dbg}: {len(func_lines.get(dbg, []))} 行")
        for segs in func_lines.get(dbg, [])[:25]:
            print("   ", repr(seg_text(segs)))
    if "--debug-skipped" in sys.argv:
        print(f"--- 省いた行の種類 {len(skipped_samples)}")
        for t, n in sorted(skipped_samples.items(), key=lambda x: -x[1])[:40]:
            print(f"  {n:5d}  {t!r}")
    if unexpandable:
        print("出力を展開できなかった関数（{tN} 用の部品は手作業で）: " + ", ".join(unexpandable))

    # 書き出し
    tr_count = 0
    with open(dst, "w", encoding="utf-8", newline="\n") as f:
        f.write("# A Highland Song 日本語化: 組み立てられた文の一覧（tools/enumerate_ink_lines.py で生成）\n")
        f.write("# ink の分岐・シャッフル・選択肢で組み立てられた完成形の文。1 つの文字列だけの行は ink_lines.txt にある。\n")
        f.write("# 形式: 英語<TAB>日本語<TAB># メモ   訳が空の行は未訳として無視される。\n")
        f.write("# r: で始まる行は正規表現ルール。訳では {1} = 穴の中身そのまま、{t1} = 穴の中身を辞書で訳したもの。\n")
        f.write("#   例: r:^I found (.+?)\\.$<TAB>{t1}を見つけた。\n")
        f.write("# 生成し直しても、同じ原文の訳は引き継がれる。\n")
        cur_knot, cur_origin = None, None
        f.write("\n# ##### 完成文 #####\n")
        for key, (memo, knot, origin) in exact.items():
            if knot != cur_knot:
                cur_knot = knot
                f.write(f"\n# ===== {knot} =====\n")
            if origin != cur_origin:
                cur_origin = origin
            val = existing.get(key, "")
            tr_count += 1 if val else 0
            f.write(f"{escape(key)}\t{escape(val)}\t# {memo}\n".replace("\t# \n", "\t#\n"))
        f.write("\n# ##### 穴のある文（正規表現ルール） #####\n")
        cur_knot = None
        for pat, (caps, memo, knot, sample) in regex.items():
            if knot != cur_knot:
                cur_knot = knot
                f.write(f"\n# ===== {knot} =====\n")
            key = "r:" + pat
            val = existing.get(key, "")
            tr_count += 1 if val else 0
            capinfo = " ".join(f"{{{n + 1}}}={c}" for n, c in enumerate(caps))
            # 正規表現は読みやすさのためエスケープせずに書く（読み込み時の \\ \n \t 変換に当たる並びは出ない）
            f.write(f"{key}\t{escape(val)}\t# {memo} | {capinfo} | 例: {sample}\n")
        f.write("\n# ##### 穴の多い文（正規表現ルール） #####\n")
        f.write("# 固定の文字が少なく何にでも一致しやすいルール。訳では必ず {tN} を使うこと（部品が辞書に無ければ一致しない）。\n")
        cur_knot = None
        for pat, (caps, memo, knot, sample) in regex_generic.items():
            if knot != cur_knot:
                cur_knot = knot
                f.write(f"\n# ===== {knot} =====\n")
            key = "r:" + pat
            val = existing.get(key, "")
            tr_count += 1 if val else 0
            capinfo = " ".join(f"{{{n + 1}}}={c}" for n, c in enumerate(caps))
            f.write(f"{key}\t{escape(val)}\t# {memo} | {capinfo} | 例: {sample}\n")
        f.write("\n# ##### 関数の出力（{tN} で引く部品） #####\n")
        cur_fn = None
        for key, fn in func_out.items():
            if fn != cur_fn:
                cur_fn = fn
                f.write(f"\n# ===== {fn}() =====\n")
            val = existing.get(key, "")
            tr_count += 1 if val else 0
            f.write(f"{escape(key)}\t{escape(val)}\t# {fn}()\n")
    print(f"書き出し: 完成文 {len(exact)} 件, 正規表現 {len(regex)} 件 + 穴の多いもの {len(regex_generic)} 件, 関数の出力 {len(func_out)} 件"
          f"（訳あり {tr_count} 件, 展開した行 {expanded_lines} 件, 展開できず省いた行 {skipped_generic} 件）: {dst}")

    if keys_out:
        with open(keys_out, "w", encoding="utf-8", newline="\n") as f:
            for key in exact:
                f.write("E\t" + escape(key) + "\n")
            for pat in list(regex) + list(regex_generic):
                f.write("R\t" + pat + "\n")
            for key in func_out:
                f.write("F\t" + escape(key) + "\n")


if __name__ == "__main__":
    sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
    main()
