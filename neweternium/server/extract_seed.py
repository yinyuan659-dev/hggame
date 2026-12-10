#!/usr/bin/env python3
"""Extract the captured startup RESPONSE profile as the seed profile for new players.
Source: tools/eternium/capture/decoded/method_startup.txt
Output: neweternium/server/seed_profile.json  (the `body.profile` object)
"""
import json, os, re

HERE = os.path.dirname(os.path.abspath(__file__))
# startup capture is truncated; use the complete updateProfile REQUEST which
# carries the full client profile in body.data.profile.
SRC = os.path.join(HERE, "..", "..", "tools", "eternium", "capture", "decoded", "method_updateProfile.txt")
OUT = os.path.join(HERE, "seed_profile.json")


def extract_first_balanced_json(text, marker):
    # find marker then the following JSON object (balanced braces)
    idx = text.index(marker)
    s = text[idx + len(marker):]
    start = s.index("{")
    depth = 0
    in_str = False
    esc = False
    for i in range(start, len(s)):
        c = s[i]
        if in_str:
            if esc:
                esc = False
            elif c == "\\":
                esc = True
            elif c == '"':
                in_str = False
        else:
            if c == '"':
                in_str = True
            elif c == "{":
                depth += 1
            elif c == "}":
                depth -= 1
                if depth == 0:
                    return s[start:i + 1]
    raise ValueError("no balanced json")


def main():
    text = open(SRC, encoding="utf-8").read()
    raw = extract_first_balanced_json(text, "--- REQUEST ---")
    env = json.loads(raw)
    profile = env["body"]["data"]["profile"]
    json.dump(profile, open(OUT, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    heroes = profile.get("heroes", {})
    print("[*] seed profile extracted ->", OUT)
    print("    heroes:", len(heroes), "top-level keys:", list(profile.keys())[:20])


if __name__ == "__main__":
    main()
