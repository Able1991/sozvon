"""One language in the settings: the call is still checked, and a clearly different language is reported."""
import json

import pytest

from sozvon_engine import langid
from sozvon_engine.pipeline import run, transcribe

from test_run import fakes, make_call  # noqa: F401  fixture


@pytest.mark.parametrize("probs,set_lang,expected", [
    ({"en": 0.95, "ru": 0.05}, "ru", ("en", 0.95)),
    ({"en": 0.6, "ru": 0.4}, "ru", None),                      # not sure enough
    ({"ru": 0.97, "en": 0.03}, "ru", None),                    # what the settings say
    ({"uk": 0.93, "ru": 0.07}, "ru", None),                    # Whisper mixes up Russian and Ukrainian: needs 97%
    ({"uk": 0.98, "ru": 0.02}, "ru", ("uk", 0.98)),
    ({"ja": 0.9, "ru": 0.1}, "ru", None),                      # only the languages Sozvon offers
    ({"de": 0.45, "en": 0.45, "ru": 0.1}, "ru", None),
])
def test_other_language(probs, set_lang, expected):
    got = langid.other_language(probs, set_lang)
    if expected is None:
        assert got is None
    else:
        assert got[0] == expected[0] and got[1] == pytest.approx(expected[1], abs=0.01)


def test_track_probs_sums_the_loudest_windows():
    audio = __import__("numpy").zeros(langid.WIN * 2, dtype="float32")
    acc = langid.track_probs(audio, lambda w: {"en": 0.5, "ru": 0.5})
    assert acc == {"en": 1.0, "ru": 1.0}


def run_one_language(monkeypatch, probs, heard):
    calls = []
    monkeypatch.setattr(langid, "load_audio", lambda wav: "audio")
    monkeypatch.setattr(langid, "track_probs", lambda audio, fn: probs)
    monkeypatch.setattr(transcribe, "whisper_track", lambda wav, mp, lang, *a, **k: calls.append(lang) or [])
    transcribe.transcribe_tracks(
        {"system": "system.wav"}, data_dir=None, model="turbo", model_path="m", allowed=["ru"], switch=False,
        prompts=transcribe.Prompts(lambda lang: ("", ""), []), log=lambda *a: None, heard=heard)
    return calls


def test_one_language_is_still_transcribed_in_it_and_the_other_is_reported(monkeypatch):
    heard = {}
    assert run_one_language(monkeypatch, {"en": 0.99, "ru": 0.01}, heard) == ["ru"]
    assert heard["system"][0] == "en"


def test_without_a_place_to_report_nothing_is_detected(monkeypatch):
    monkeypatch.setattr(langid, "track_probs", lambda *a: pytest.fail("detection ran"))
    monkeypatch.setattr(transcribe, "whisper_track", lambda *a, **k: [])
    transcribe.transcribe_tracks(
        {"system": "system.wav"}, data_dir=None, model="turbo", model_path="m", allowed=["ru"], switch=False,
        prompts=transcribe.Prompts(lambda lang: ("", ""), []), log=lambda *a: None)


def test_the_hint_lands_in_call_json_and_goes_away_on_the_next_run(tmp_path, capsys, fakes, monkeypatch):
    def tracks_heard(tr, **kw):
        kw["heard"]["system"] = ("en", 0.98)
        kw["heard"]["mic"] = ("de", 0.91)
        return {"mic": [(0.0, 2.0, "Hi.")], "system": [(3.0, 5.0, "Hello.")]}, {"mic": "ru", "system": "ru"}
    monkeypatch.setattr(transcribe, "transcribe_tracks", tracks_heard)
    d = make_call(tmp_path, {"id": "2026-11-04 15-01", "status": "recorded", "languages": "ru"})
    assert run.main([str(d)]) == 0
    assert json.loads((d / "call.json").read_text())["language_hint"] == {"set": "ru", "heard": "en"}

    fakes.clear()
    monkeypatch.setattr(transcribe, "transcribe_tracks", lambda tr, **kw: (
        {"mic": [(0.0, 2.0, "Привет.")]}, {"mic": "ru"}))
    assert run.main([str(d)]) == 0
    assert "language_hint" not in json.loads((d / "call.json").read_text())


def test_several_languages_in_the_settings_give_no_hint(tmp_path, capsys, fakes, monkeypatch):
    d = make_call(tmp_path, {"id": "2026-11-04 15-01", "status": "recorded", "languages": "ru,en"})
    assert run.main([str(d)]) == 0
    assert fakes.get("heard") is None
