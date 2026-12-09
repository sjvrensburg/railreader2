#!/usr/bin/env python3
"""Speak one line with Phonon (Rail Narrator's speech library) into a WAV file.

    phonon.py VOICE SEED OUT.wav TEXT

Uses the library Rail Narrator's tools/demo/setup-models.sh copies out (RR_DEMO_PHONON_LIB) and the
model its app downloads (RR_DEMO_PHONON_MODEL). 24 kHz mono, as the library speaks.
"""
import ctypes, os, struct, sys, wave

LIB = os.path.expanduser(os.environ.get("RR_DEMO_PHONON_LIB", "~/Projects/rail-narrator/tools/demo/models/libptts_ffi.so"))
MODEL = os.path.expanduser(os.environ.get("RR_DEMO_PHONON_MODEL", "~/.local/share/rail-narrator/phonon/phonon-31m-en"))


class Result(ctypes.Structure):
    _fields_ = [("frames", ctypes.c_uint32), ("samples", ctypes.c_size_t), ("ttfa", ctypes.c_double), ("total", ctypes.c_double)]


CALLBACK = ctypes.CFUNCTYPE(ctypes.c_uint8, ctypes.POINTER(ctypes.c_float), ctypes.c_size_t, ctypes.c_void_p)


def speak(voice, seed, text):
    os.environ.setdefault("RAYON_NUM_THREADS", "8")
    lib = ctypes.CDLL(LIB)
    lib.ptts_new.restype = ctypes.c_void_p
    lib.ptts_new.argtypes = [ctypes.c_char_p, ctypes.c_uint32, ctypes.c_char_p]
    lib.ptts_set_voice.argtypes = [ctypes.c_void_p, ctypes.c_char_p]
    lib.ptts_set_seed.argtypes = [ctypes.c_void_p, ctypes.c_uint64]
    lib.ptts_speak.argtypes = [ctypes.c_void_p, ctypes.c_char_p, CALLBACK, ctypes.c_void_p, ctypes.POINTER(Result)]
    lib.ptts_last_error.restype = ctypes.c_char_p
    lib.ptts_last_error.argtypes = [ctypes.c_void_p]
    h = lib.ptts_new(MODEL.encode(), 0, b"en")
    if not h:
        sys.exit("phonon: could not load the model")
    if not lib.ptts_set_voice(h, voice.encode()):
        sys.exit(f"phonon: no voice {voice}: {lib.ptts_last_error(h)}")
    lib.ptts_set_seed(h, seed)
    out = []

    @CALLBACK
    def on_audio(ptr, n, user):
        out.extend(ptr[:n])
        return 1

    if not lib.ptts_speak(h, text.encode(), on_audio, None, ctypes.byref(Result())):
        sys.exit(f"phonon: {lib.ptts_last_error(h)}")
    return out


if __name__ == "__main__":
    voice, seed, path, text = sys.argv[1], int(sys.argv[2]), sys.argv[3], sys.argv[4]
    samples = speak(voice, seed, text)
    with wave.open(path, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(24000)
        w.writeframes(b"".join(struct.pack("<h", max(-32767, min(32767, int(s * 32767)))) for s in samples))
