"""How many records each answer of Claude saved, from the times in a run's folder: python answers.py RUNFOLDER [REQUEST]"""
import json, os, re, sys

folder, n = sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else "1"


def ms(t): return (int(t[:2]) * 3600 + int(t[3:5]) * 60) * 1000 + round(float(t[6:]) * 1000)


# "whole" is how long the answer took to come, so it was asked for that long before its line.
log = open(os.path.join(folder, f"cue-{n}.log"), encoding="utf-8").read()
asked = sorted(ms(m[1]) - int(m[2]) for m in re.finditer(r"(?m)^(\S+) claude: \w+: first word \d+ ms, whole (\d+) ms", log))
if not asked: sys.exit("no answers in the log")
end = ms(re.findall(r"(?m)^(\S+) ", log)[-1])
at = os.path.join(folder, "records.jsonl")
lines = [json.loads(l) for l in open(at, encoding="utf-8")] if os.path.exists(at) else []
saves = [(ms(r["at"]), r["ok"]) for r in lines if "ok" in r]
saves = [s for s in saves if asked[0] <= s[0] <= end + 1000]
per = [sum(a <= t < b and ok for t, ok in saves) for a, b in zip(asked, asked[1:] + [end + 1001])]
print(f"request {n}: {len(asked)} answers, records saved by each: {per}; most in one: {max(per)}")
print("roster reads: " + "; ".join(re.findall(r"eyes: read \S+: .*characters.*", log)[:12]))
print(f"goes on below in {len(re.findall('goes on below', log))} reads; held: {log.count('was held back')}; still shown after a save: {log.count('still shows the last item')}")
