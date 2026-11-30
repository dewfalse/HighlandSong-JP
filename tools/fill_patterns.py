"""
組み合わせで大量に生まれる定型文（ラジオ塔の天気予報もどき、転んだときの「〜をひねった！」、
雪に突っこんだときの「ぶはっ！」など）の下訳を、語の対応表から機械的に作る。

ink_assembled.txt の未訳行のうち、下のパターンに合うものについて 英語<TAB>日本語 を書き出す。
出力は tools/drafts.py apply でそのまま取りこめる。

使い方:
  py -3 -I tools/fill_patterns.py > batch.txt
  py -3 -I tools/drafts.py apply batch.txt
"""
import io
import os
import re
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
ASM = os.path.join(HERE, "..", "translations", "ink_assembled.txt")

# ===== ラジオ塔（pylon_kickrope）: 船舶向け気象通報のもじり "_Malin, going steady!_" =====
AREAS = {
    "": "", "Rockall": "ロッコール", "Moira": "モイラ", "Massive": "マッシブ", "Malin": "マリン",
    "Forth": "フォース", "Firbright": "ファーブライト", "Doggerel": "ドッゲレル", "Beltane": "ベルテイン",
    "Beastnet": "ビーストネット", "Beachhead": "ビーチヘッド",
}
VERBS = {
    "going": "進行", "moving": "移動", "turning": "旋回", "shrinking": "縮小", "rising": "上昇",
    "falling": "下降", "dropping": "降下", "blowing": "吹走", "beating": "強打",
}
ADVS = {
    "": "", "westerly": "西寄りに", "easterly": "東寄りに", "northerly": "北寄りに", "southerly": "南寄りに",
    "steady": "一定に", "roundabout": "ぐるりと", "ready": "いつでも", "rapidly": "急速に",
    "over": "ひっくり返って", "hard": "激しく", "fearfully": "恐ろしく",
}
PYLON = re.compile(r"^_(\w*), (\w+) ?(\w*)!_$")


def pylon(en):
    m = PYLON.match(en)
    if not m or m.group(1) not in AREAS or m.group(2) not in VERBS or m.group(3) not in ADVS:
        return None
    area = AREAS[m.group(1)]
    body = ADVS[m.group(3)] + VERBS[m.group(2)] + "中"
    return "_" + (area + "、" if area else "") + body + "！_"


# ===== 転んだとき（TRIGGER_fall / injuredMyBit）: "And I twisted my damned ankle!" =====
HURT_VERBS = {
    "banged": "ぶつけた", "bent": "くじいた", "cut": "切った", "grazed": "すりむいた",
    "scraped": "すりむいた", "twisted": "ひねった",
}
BODY = {
    "ankle": "足首", "elbow": "ひじ", "foot": "足", "knee": "ひざ", "palm": "手のひら",
    "toe": "つま先", "wrist": "手首",
}
CURSE = {"": "", "damned ": "くそっ、", "ruddy ": "もう、"}
END = {"": "", "!": "！", ".": "。", "...": "……"}
HURT = re.compile(r"^(And )?I (\w+) my (damned |ruddy )?(\w+)(!|\.\.\.|\.)?$")


def hurt(en):
    m = HURT.match(en)
    if not m or m.group(2) not in HURT_VERBS or m.group(4) not in BODY:
        return None
    return (("しかも、" if m.group(1) else "") + CURSE[m.group(3) or ""]
            + BODY[m.group(4)] + "を" + HURT_VERBS[m.group(2)] + END[m.group(5) or ""])


# ===== 雪や水に顔から突っこんだとき（TRIGGER_fallSoftLanding）: "brbfbshwf!" =====
SPLUTTERS = ["ぶはっ！", "ぺっぺっ！", "ぷはっ！", "ぶふっ！", "ふががっ！", "ぺっ！"]
SPLUTTER = re.compile(r"^[bfhmprstw]{3,}!$")


def splutter(en):
    if not SPLUTTER.match(en):
        return None
    return SPLUTTERS[zlib.crc32(en.encode()) % len(SPLUTTERS)]


RULES = [pylon, hurt, splutter]


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    seen = set()
    with io.open(ASM, encoding="utf-8-sig") as f:
        for line in f:
            if line.startswith("#") or not line.strip():
                continue
            parts = line.rstrip("\n").split("\t")
            en = parts[0]
            if len(parts) > 1 and parts[1].strip():
                continue
            if en in seen:
                continue
            for rule in RULES:
                ja = rule(en)
                if ja:
                    print(f"{en}\t{ja}")
                    seen.add(en)
                    break


if __name__ == "__main__":
    main()
