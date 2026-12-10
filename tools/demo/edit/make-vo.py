#!/usr/bin/env python3
"""The films' voice-over, in a British female voice: by default the locked voice "analyst" of a VoxCPM2
speech server (github.com/sjvrensburg/voxcpm2-speech-server, on 127.0.0.1:8115), or Phonon (Rail
Narrator's speech library, phonon.py: RR_DEMO_VO_ENGINE=phonon) or a ZONOS3-Mini server (=zonos).

    make-vo.py [NAME_PREFIX ...]   # e.g. rail; default every line of vo.tsv
                                   # needs whisper.cpp, and Phonon or the ZONOS3 server (see README)

Ported from Rail Narrator's make-vo.py. Each line of vo.tsv is spoken with a few seeds; the first take
that Whisper hears as the words written is kept, trimmed of silence and brought to -16 LUFS. Nothing is
kept that was not heard back correctly. A line already made with the same words and voice is left as it
is (RR_DEMO_VO_FORCE=1 makes it again). Writes out/edit/vo/<name>.wav and vo.json (each line's length);
RR_DEMO_VO_DIR names another folder than "vo", so a second voice can be made beside the first.
"""
import json, os, re, subprocess, sys, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(os.path.join(HERE, "..", "out", "edit", os.environ.get("RR_DEMO_VO_DIR", "vo")))
URL = os.environ.get("RR_DEMO_ZONOS", "http://127.0.0.1:19191")
ENGINE = os.environ.get("RR_DEMO_VO_ENGINE", "voxcpm2")
VOXCPM2 = os.environ.get("RR_DEMO_VOXCPM2", "http://127.0.0.1:8115")
VOICE = os.environ.get("RR_DEMO_VO_VOICE", {"phonon": "Maeve", "voxcpm2": "analyst"}.get(ENGINE, "default_43a38d87b562b77a"))
WHISPER = os.path.expanduser(os.environ.get("RR_DEMO_WHISPER", "~/src/whisper.cpp/build-rocm/bin/whisper-cli"))
MODEL = os.path.expanduser(os.environ.get("RR_DEMO_WHISPER_MODEL", "~/src/whisper.cpp/models/ggml-large-v3.bin"))
SEEDS = [int(s) for s in os.environ.get("RR_DEMO_VO_SEEDS", "7,11,23,42,101,202,303,404").split(",")]


def words(s):
    """What must be heard: lower-case words; the app's name however Whisper spells it."""
    s = s.lower().replace("rail reader", "railreader").replace("railreader 2", "railreader2")
    s = re.sub(r"railreader( two|-2| 2)?\b", "railreader2", s).replace("colour", "color")
    numbers = {"one": "1", "two": "2", "three": "3", "four": "4", "five": "5"}
    return [numbers.get(w, w) for w in re.findall(r"[a-z0-9]+", s.replace("'", ""))]


def heard(wav):
    r = subprocess.run([WHISPER, "-m", MODEL, "-f", wav, "-nt", "-np", "-l", "en",
                        "--prompt", "RailReader2, a PDF viewer."], capture_output=True, text=True)
    return " ".join(r.stdout.split())


def duration(path):
    return float(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0",
                                 path], capture_output=True, text=True).stdout)


os.makedirs(OUT, exist_ok=True)
index = os.path.join(OUT, "vo.json")
report = json.load(open(index))["lines"] if os.path.exists(index) else {}
prefixes = sys.argv[1:]
for line in open(os.path.join(HERE, "vo.tsv")):
    name, text = line.rstrip("\n").split("\t")
    if prefixes and not any(name.startswith(p + "-") for p in prefixes):
        continue
    final = os.path.join(OUT, name + ".wav")
    made = report.get(name, {})
    if (made.get("text"), made.get("voice")) == (text, f"{ENGINE}/{VOICE}") and os.path.exists(final) \
            and not os.environ.get("RR_DEMO_VO_FORCE"):
        continue
    for seed in SEEDS:
        raw = os.path.join(OUT, f"{name}.seed{seed}.wav")
        if ENGINE == "phonon":
            subprocess.run([sys.executable, "-I", os.path.join(HERE, "phonon.py"), VOICE, str(seed), raw, text], check=True)
        else:
            url, model = (VOXCPM2, "voxcpm2") if ENGINE == "voxcpm2" else (URL, "zonos3")
            body = json.dumps({"model": model, "voice": VOICE, "input": text, "response_format": "wav", "seed": seed})
            req = urllib.request.Request(url + "/v1/audio/speech", body.encode(), {"content-type": "application/json"})
            open(raw, "wb").write(urllib.request.urlopen(req, timeout=300).read())
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", raw, "-ar", "16000", "-ac", "1", raw + ".16k.wav"], check=True)
        got = heard(raw + ".16k.wav")
        os.remove(raw + ".16k.wav")
        ok = words(got) == words(text)
        print(f"{name} seed {seed}: {'ok ' if ok else 'NO '} {got}", flush=True)
        if ok:
            subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", raw, "-af",
                            "silenceremove=start_periods=1:start_threshold=-45dB:start_silence=0.05,areverse,"
                            "silenceremove=start_periods=1:start_threshold=-45dB:start_silence=0.15,areverse,"
                            "loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000", "-ac", "2", final], check=True)
            report[name] = {"text": text, "voice": f"{ENGINE}/{VOICE}", "seed": seed, "seconds": round(duration(final), 2), "heard": got}
            os.remove(raw)
            break
        os.remove(raw)
    else:
        sys.exit(f"{name}: no take was heard back as written")
wanted = [l.split("\t")[0] for l in open(os.path.join(HERE, "vo.tsv"))]
for name in [n for n in report if n not in wanted]:   # a line taken out of vo.tsv
    del report[name]
    if os.path.exists(os.path.join(OUT, name + ".wav")):
        os.remove(os.path.join(OUT, name + ".wav"))
json.dump({"engine": ENGINE, "voice": VOICE, "lines": report}, open(index, "w"), indent=1)
print(json.dumps({k: v["seconds"] for k, v in report.items()}))
