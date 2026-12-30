"""GigaAM / Parakeet via onnx-asr (without the models themselves)."""
from types import SimpleNamespace

import numpy as np

from sozvon_engine import asr_onnx, models


def test_known_models():
    assert asr_onnx.is_onnx("gigaam") and asr_onnx.is_onnx("parakeet")
    assert not asr_onnx.is_onnx("turbo")


def test_is_downloaded(tmp_path):
    assert not models.is_downloaded(tmp_path, "gigaam")
    d = models.model_dir(tmp_path, "gigaam")
    d.mkdir(parents=True)
    for f in models.MODELS["gigaam"]["files"]:
        (d / f).write_text("x")
    assert not models.is_downloaded(tmp_path, "gigaam"), "without the VAD it is not ready"
    models.vad_dir(tmp_path).mkdir(parents=True)
    for f in models.VAD["files"]:
        (models.vad_dir(tmp_path) / f).write_text("x")
    assert models.is_downloaded(tmp_path, "gigaam")


def test_transcribe_keeps_text_segments(monkeypatch, tmp_path):
    class Fake:
        def recognize(self, audio, sample_rate):
            assert sample_rate == 16000
            return [SimpleNamespace(start=0.5, end=2.0, text=" Привет "),
                    SimpleNamespace(start=3.0, end=3.5, text="  ")]
    monkeypatch.setitem(asr_onnx._cache, "gigaam", Fake())
    out = asr_onnx.transcribe(tmp_path, "gigaam", np.zeros(16000, np.float32))
    assert out == [(0.5, 2.0, "Привет")]


def recognize_calls(monkeypatch, model):
    """The keyword arguments the model gets from transcribe()."""
    calls = []

    class Fake:
        def recognize(self, audio, **kw):
            calls.append(kw)
            return []
    monkeypatch.setitem(asr_onnx._cache, model, Fake())
    return calls


def test_the_multilingual_model_is_told_the_call_languages(monkeypatch, tmp_path):
    calls = recognize_calls(monkeypatch, "gigaam-multi")
    audio = np.zeros(16000, np.float32)
    for allowed in (["ru"], ["ru", "en"], ["ru", "uk"], ["uk"], None):
        asr_onnx.transcribe(tmp_path, "gigaam-multi", audio, allowed)
    # Ukrainian is not in the model, and an unknown code makes onnx-asr refuse the whole track.
    assert [c.get("language") for c in calls] == ["ru", "ru-en", "ru", None, None]


def test_models_without_a_language_choice_get_none(monkeypatch, tmp_path):
    for model in ("gigaam", "parakeet"):
        calls = recognize_calls(monkeypatch, model)
        asr_onnx.transcribe(tmp_path, model, np.zeros(16000, np.float32), ["ru"])
        assert calls == [{"sample_rate": 16000}]


def test_every_onnx_model_is_known_to_onnx_asr():
    """The locked onnx-asr knows the names in models.json (GigaAM Multilingual v2 came in 0.13)."""
    from typing import get_args

    from onnx_asr import loader
    known = {n for v in vars(loader).values() for n in get_args(v) if isinstance(n, str)}
    names = {m["onnx_name"] for m in models.MODELS.values() if m["kind"] == "onnx"}
    assert names <= known, names - known
