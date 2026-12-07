#!/usr/bin/env python3
"""Fictional projects and calls matching the Claude Design boards (Main, CallsTranscript, CallsNoAudio and
the rest), so the app's screens can be compared with the designs 1:1. No real clients.

  tools/demo_data.py [<dir>] [--today YYYY-MM-DD] [--no-audio] [--lang en]
      ->  <dir>/engine (profiles, .env, voices) and <dir>/Calls (calls); <dir> defaults to build/demo

--lang en writes the same calls in English, for screenshots of the English interface.

Dates are relative to today, so the sidebar groups read "Вчера", then two and three days ago, as in the
designs (drawn on 2026-11-06: "Вчера" = 5 ноября, then 4 and 3 ноября 2026 г.). `--today 2026-11-06`
pins them to the designs' dates on any day.

Audio: billing webhooks gets real speech (macOS `say` placed at the transcript times, padded to 22:43,
encoded with ffmpeg) when `say` and `ffmpeg` are available. Without them (the CI runner has no ffmpeg), it gets
synthetic talk instead, and so does "договор с подрядчиком" (the trim and silence hint screens): speech-like
bursts in turns, mic for the user and system for everyone else, silent for the head its "silence" claims,
encoded to AAC with /usr/bin/afconvert at a low rate (a few MB). Other calls, and any call when afconvert is
missing, get placeholder tracks of the right size. `--no-audio` skips all of it.

Run the app on it:
  build/Demo.app/Contents/MacOS/Sozvon -engineDir <dir>/engine -callsDir <dir>/Calls ...
or
  defaults write io.github.able1991.sozvon engineDir <dir>/engine
  defaults write io.github.able1991.sozvon callsDir  <dir>/Calls

Project dot colors in the designs: Northwind blue, Acme purple, Студия «Луч» teal (tokens project-blue,
project-purple, project-teal). The app derives the color from the name, see projectColor in CallsView.swift.
"""
import array
import json
import math
import os
import random
import shutil
import subprocess
import sys
import tempfile
import wave
from datetime import date, datetime, time, timedelta, timezone
from pathlib import Path

args = [a for a in sys.argv[1:] if not a.startswith("--")]
today = date.today()
if "--today" in sys.argv:
    today = date.fromisoformat(sys.argv[sys.argv.index("--today") + 1])
    args = [a for a in args if a != sys.argv[sys.argv.index("--today") + 1]]
with_audio = "--no-audio" not in sys.argv
english = "--lang" in sys.argv and sys.argv[sys.argv.index("--lang") + 1] == "en"
if "--lang" in sys.argv:
    args = [a for a in args if a != sys.argv[sys.argv.index("--lang") + 1]]

root = Path(args[0] if args else "build/demo").resolve()
eng, calls = root / "engine", root / "Calls"
shutil.rmtree(calls, ignore_errors=True)
shutil.rmtree(eng / "voices", ignore_errors=True)
(eng / "profiles").mkdir(parents=True, exist_ok=True)
(eng / "voices").mkdir(parents=True, exist_ok=True)
calls.mkdir(parents=True, exist_ok=True)
(eng / ".env").write_text(f"CALL_ME_NAME={'Anna' if english else 'Аня'}\nSOZVON_LLM=claude\nSOZVON_LANGUAGE={'en,ru' if english else 'ru,en'}\nSOZVON_MODEL=turbo\n")

ME = "Аня"

# English for --lang en: whole names and topics, and line by line for the summaries and transcripts.
EN = {
    "Аня": "Anna", "Олег": "Oleg", "Иван Петров": "Ivan Petrov", "Мария Соколова": "Maria Sokolova",
    "Екатерина Лебедева": "Ekaterina Lebedeva", "Студия «Луч»": "Luch Studio",
    "Мобильное приложение доставки: спринты, релизы, подрядчики.": "Delivery mobile app: sprints, releases, contractors.",
    "Партнёрская интеграция и биллинг.": "Partner integration and billing.",
    "Съёмка для каталога и новый сайт.": "Catalog shoot and the new website.",
    "релиз-кандидат": "release candidate", "спринт": "sprint", "каталог": "catalog", "лукбук": "lookbook", "ретушь": "retouching",
    "планирование спринта": "sprint planning", "съёмка для каталога": "catalog shoot",
    "договор с подрядчиком": "contractor agreement", "онбординг Sarah": "Sarah's onboarding", "ретро по релизу": "release retro",
    "созвон с бухгалтерией": "call with accounting", "идея для онбординга": "onboarding idea",
    "## Коротко": "## Summary", "## Решения": "## Decisions", "## Задачи": "## Action Items",
    "## Главная мысль": "## Main Point", "## Анализ": "## Analysis",
    "Договорились о схеме вебхуков для счетов: Northwind отправляет события с подписью в заголовке, повтор при ошибке до трёх раз с паузой. Ключи для песочницы придут в пятницу, боевые после приёмки.":
        "Agreed on the webhook scheme for invoices: Northwind sends signed events with the signature in a header, and retries up to three times with a pause on failure. Sandbox keys arrive on Friday, production keys after acceptance.",
    "- Подпись запроса: HMAC в заголовке `X-Signature`, ключ выдаёт Northwind.": "- Request signature: HMAC in the `X-Signature` header, the key comes from Northwind.",
    "- Повторы: 3 попытки, пауза 30 с, 5 мин, 30 мин.": "- Retries: 3 attempts, pauses of 30 s, 5 min, 30 min.",
    "- Событие invoice.paid уходит один раз, дубли режем по id.": "- The invoice.paid event is sent once, duplicates are dropped by id.",
    "- [ ] Sarah: Прислать ключи для песочницы, пятница": "- [ ] Sarah: Send the sandbox keys, Friday",
    "- [ ] Tom: Описать формат событий в документации": "- [ ] Tom: Describe the event format in the documentation",
    "- [ ] Аня: Проверить повторы на тестовом стенде": "- [ ] Anna: Check the retries on the test bench",
    "Привет, Sarah. Давай пройдёмся по вебхукам для счетов, у нас было три открытых вопроса.": "Hi Sarah. Let's go over the invoice webhooks, we had three open questions.",
    "По подписи предлагаю HMAC в заголовке, ключ выдаёте вы. Повторы: три попытки с растущей паузой.": "For the signature I suggest HMAC in a header, with a key from you. Retries: three attempts with a growing pause.",
    "Договорились: ключи для песочницы в пятницу, боевые после приёмки.": "Agreed: sandbox keys on Friday, production keys after acceptance.",
    "Да, id не меняем между повторами. Tom, опишешь формат событий в документации к среде?": "Yes, the id stays the same between retries. Tom, can you describe the event format in the docs by Wednesday?",
    "Отлично. Тогда последнее: лимит на размер события.": "Great. One last thing: the event size limit.",
    "Спросить у Sarah про лимит на размер события, в прошлом проекте упирались в 64 КБ.": "Ask Sarah about the event size limit, we hit 64 KB on the last project.",
    "Боевые ключи только после приёмки, не раньше. Напомнить Tom.": "Production keys only after acceptance, not before. Remind Tom.",
    "Спланировали спринт: API заказов, экран профиля и починка push-уведомлений. Олег берёт API, Иван экран профиля.": "Planned the sprint: the orders API, the profile screen and fixing push notifications. Oleg takes the API, Ivan the profile screen.",
    "- Спринт две недели, демо в пятницу.": "- Two-week sprint, demo on Friday.",
    "- Push-уведомления чиним до новых фич.": "- Push notifications get fixed before new features.",
    "- [ ] Олег: API заказов, среда": "- [ ] Oleg: Orders API, Wednesday",
    "- [ ] Иван Петров: Экран профиля, пятница": "- [ ] Ivan Petrov: Profile screen, Friday",
    "Начнём. Что берём в спринт?": "Let's start. What goes into the sprint?",
    "Предлагаю API заказов и экран профиля, и сначала починить push-уведомления.": "I suggest the orders API and the profile screen, and fixing push notifications first.",
    "Экран профиля мой, к пятнице успею.": "The profile screen is mine, I'll have it by Friday.",
    "Обсудили съёмку для каталога: 40 образов, два дня в студии, ретушь за неделю.": "Discussed the catalog shoot: 40 looks, two days in the studio, retouching within a week.",
    "- [ ] Екатерина Лебедева: Список образов, вторник": "- [ ] Ekaterina Lebedeva: List of looks, Tuesday",
    "Предлагаю снимать два дня: первый день одежда, второй аксессуары.": "I suggest two days of shooting: clothes on the first, accessories on the second.",
    "Подходит. Ретушь успеете за неделю?": "Works for me. Can you do the retouching in a week?",
    "Прошлись по договору с подрядчиком: сроки этапов, приёмка и штрафы за просрочку.": "Went through the contractor agreement: stage deadlines, acceptance and late penalties.",
    "- Оплата по этапам, 30% аванс.": "- Payment by stage, 30% up front.",
    "- [ ] Мария Соколова: Правки юриста в договор, понедельник": "- [ ] Maria Sokolova: The lawyer's edits to the agreement, Monday",
    "Юрист просит добавить приёмку по каждому этапу.": "The lawyer asks to add acceptance for each stage.",
    "Согласна, и аванс не больше тридцати процентов.": "Agreed, and no more than thirty percent up front.",
    "Ретро по релизу 2.4: релиз прошёл без откатов, но тестирование заняло на два дня больше плана.": "Retro on release 2.4: no rollbacks, but testing took two days longer than planned.",
    "- Релиз-кандидат собираем в понедельник, а не в среду.": "- The release candidate is built on Monday, not Wednesday.",
    "- [ ] Иван Петров: Чек-лист регресса в TestFlight": "- [ ] Ivan Petrov: Regression checklist in TestFlight",
    "Что прошло хорошо в релизе 2.4?": "What went well in release 2.4?",
    "Без откатов, но регресс занял на два дня больше.": "No rollbacks, but regression testing took two days longer.",
    "Давайте собирать релиз-кандидат в понедельник.": "Let's build the release candidate on Monday.",
    "Как понятнее начать онбординг: экран с тремя шагами или сразу пробный проект. Склоняюсь к пробному проекту.": "How to start the onboarding more clearly: a screen with three steps or a trial project right away. Leaning toward the trial project.",
    "- Пробный проект показывает ценность сразу.": "- A trial project shows the value right away.",
    "- Не проверено на людях, которые продукт не знают.": "- Not checked with people who don't know the product.",
    "- [ ] Аня: Набросать пробный проект, пятница": "- [ ] Anna: Sketch the trial project, Friday",
    "Думаю, как начать онбординг. Экран с тремя шагами или сразу пробный проект, скорее второе.": "Thinking about how to start the onboarding. A screen with three steps or a trial project right away, probably the second.",
}


def t(s):
    """Text in the language of the demo data: --lang en replaces known strings, line by line."""
    if not english or not isinstance(s, str):
        return s
    return "\n".join(EN.get(x, x) for x in s.split("\n"))


PROFILES = {
    "acme": {"title": "Acme", "context": "Мобильное приложение доставки: спринты, релизы, подрядчики.",
             "people": ["Иван Петров", "Мария Соколова", "Олег"], "terms": ["TestFlight", "релиз-кандидат", "спринт", "API"]},
    "northwind": {"title": "Northwind", "context": "Партнёрская интеграция и биллинг.",
                  "people": ["Sarah Miller", "Tom Baker"], "terms": ["webhook", "invoice.paid", "HMAC", "X-Signature", "sandbox"]},
    "studio": {"title": "Студия «Луч»", "context": "Съёмка для каталога и новый сайт.",
               "people": ["Екатерина Лебедева"], "terms": ["каталог", "лукбук", "ретушь"]},
}
for p in (eng / "profiles").glob("*.json"):
    p.unlink()
for slug, p in PROFILES.items():
    p = {**p, "title": t(p["title"]), "context": t(p["context"]), "people": [t(x) for x in p["people"]],
         "terms": [t(x) for x in p["terms"]]}
    (eng / "profiles" / f"{slug}.json").write_text(
        json.dumps({"schema": 1, **p, "replacements": []}, ensure_ascii=False, indent=2))


def day(n):
    """n days before today."""
    return today - timedelta(days=n)


def utc(d, hh, mm, ss=0):
    """Local wall time on day d as ISO 8601 UTC."""
    local = datetime.combine(d, time(hh, mm, ss)).astimezone()
    return local.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def stamp(sec):
    return f"{sec // 60:02d}:{sec % 60:02d}"


# ---------------------------------------------------------------- billing webhooks (Main, CallsTranscript)

BILLING_SUMMARY = """## Коротко
Договорились о схеме вебхуков для счетов: Northwind отправляет события с подписью в заголовке, повтор при ошибке до трёх раз с паузой. Ключи для песочницы придут в пятницу, боевые после приёмки.

## Решения
- Подпись запроса: HMAC в заголовке `X-Signature`, ключ выдаёт Northwind.
- Повторы: 3 попытки, пауза 30 с, 5 мин, 30 мин.
- Событие invoice.paid уходит один раз, дубли режем по id.

## Задачи
- [ ] Sarah: Прислать ключи для песочницы, пятница
- [ ] Tom: Описать формат событий в документации
- [ ] Аня: Проверить повторы на тестовом стенде"""

# (seconds, speaker, text); the 1:42 line is marked important (star).
BILLING_LINES = [
    (3, ME, "Привет, Sarah. Давай пройдёмся по вебхукам для счетов, у нас было три открытых вопроса."),
    (9, "Sarah Miller", "Sure. We need a retry policy and a signature header, and I want to agree on the event names before the sandbox keys go out."),
    (31, ME, "По подписи предлагаю HMAC в заголовке, ключ выдаёте вы. Повторы: три попытки с растущей паузой."),
    (58, "Tom Baker", "Works for me. Thirty seconds, five minutes, thirty minutes. After that we flag it on our side."),
    (102, ME, "Договорились: ключи для песочницы в пятницу, боевые после приёмки."),
    (135, "Sarah Miller", "One more thing: invoice.paid must be sent exactly once. If you retry, we dedupe by id, so keep the id stable."),
    (194, ME, "Да, id не меняем между повторами. Tom, опишешь формат событий в документации к среде?"),
    (220, "Tom Baker", "Yes, I'll have a draft by Wednesday and share the link in the thread."),
    (242, ME, "Отлично. Тогда последнее: лимит на размер события."),
]
BILLING_MARKS = [102.0]
BILLING_SECONDS = 22 * 60 + 43
BILLING_NOTES = [
    {"id": "4f6c2d1e-8a3b-4c5d-9e7f-0a1b2c3d4e51", "at": utc(day(1), 16, 2),
     "text": "Спросить у Sarah про лимит на размер события, в прошлом проекте упирались в 64 КБ.", "source": "app"},
    {"id": "4f6c2d1e-8a3b-4c5d-9e7f-0a1b2c3d4e52", "at": utc(day(1), 16, 5),
     "text": "Боевые ключи только после приёмки, не раньше. Напомнить Tom.", "source": "claude-code"},
]

# ---------------------------------------------------------------- the other calls (sidebar of every Calls board)

SPRINT_SUMMARY = """## Коротко
Спланировали спринт: API заказов, экран профиля и починка push-уведомлений. Олег берёт API, Иван экран профиля.

## Решения
- Спринт две недели, демо в пятницу.
- Push-уведомления чиним до новых фич.

## Задачи
- [ ] Олег: API заказов, среда
- [ ] Иван Петров: Экран профиля, пятница"""
SPRINT_LINES = [
    (4, ME, "Начнём. Что берём в спринт?"),
    (11, "Олег", "Предлагаю API заказов и экран профиля, и сначала починить push-уведомления."),
    (27, "Иван Петров", "Экран профиля мой, к пятнице успею."),
]

PHOTO_SUMMARY = """## Коротко
Обсудили съёмку для каталога: 40 образов, два дня в студии, ретушь за неделю.

## Задачи
- [ ] Екатерина Лебедева: Список образов, вторник"""
PHOTO_LINES = [
    (5, "Екатерина Лебедева", "Предлагаю снимать два дня: первый день одежда, второй аксессуары."),
    (19, ME, "Подходит. Ретушь успеете за неделю?"),
]

CONTRACT_SUMMARY = """## Коротко
Прошлись по договору с подрядчиком: сроки этапов, приёмка и штрафы за просрочку.

## Решения
- Оплата по этапам, 30% аванс.

## Задачи
- [ ] Мария Соколова: Правки юриста в договор, понедельник"""
CONTRACT_LINES = [
    # Speech starts after the quiet first six minutes (see its "silence" in CALLS).
    (378, "Мария Соколова", "Юрист просит добавить приёмку по каждому этапу."),
    (393, ME, "Согласна, и аванс не больше тридцати процентов."),
]

ONBOARD_SUMMARY = """## Summary
Walked Sarah through the API sandbox and the billing dashboard.

## Action Items
- [ ] Sarah: Share the test account list"""
ONBOARD_LINES = [
    (3, ME, "Sarah, welcome! Let me show you the sandbox first."),
    (12, "Sarah Miller", "Great, I mostly need the billing endpoints."),
]

RETRO_SUMMARY = """## Коротко
Ретро по релизу 2.4: релиз прошёл без откатов, но тестирование заняло на два дня больше плана.

## Решения
- Релиз-кандидат собираем в понедельник, а не в среду.

## Задачи
- [ ] Иван Петров: Чек-лист регресса в TestFlight"""
RETRO_LINES = [
    (5, ME, "Что прошло хорошо в релизе 2.4?"),
    (13, "Иван Петров", "Без откатов, но регресс занял на два дня больше."),
    (30, "Олег", "Давайте собирать релиз-кандидат в понедельник."),
]

# A reflection: the user alone, thinking out loud (call.json "kind": "reflection").
REFLECTION_SUMMARY = """## Главная мысль
Как понятнее начать онбординг: экран с тремя шагами или сразу пробный проект. Склоняюсь к пробному проекту.

## Анализ
- Пробный проект показывает ценность сразу.
- Не проверено на людях, которые продукт не знают.

## Задачи
- [ ] Аня: Набросать пробный проект, пятница"""
REFLECTION_LINES = [
    (2, ME, "Думаю, как начать онбординг. Экран с тремя шагами или сразу пробный проект, скорее второе."),
]

# (days ago, hh, mm, profile, topic, names, seconds, languages, status, summary, lines, extra call.json)
CALLS = [
    (1, 15, 30, "northwind", "billing webhooks", ["Sarah Miller", "Tom Baker"], BILLING_SECONDS, "ru,en", "done",
     BILLING_SUMMARY, BILLING_LINES, {"marks": BILLING_MARKS, "notes": BILLING_NOTES}),
    # A reflection in the list, below the call that the window opens on.
    (1, 12, 45, "", "идея для онбординга", [ME], 4 * 60 + 36, "ru", "done",
     REFLECTION_SUMMARY, REFLECTION_LINES, {"kind": "reflection"}),
    (1, 11, 0, "acme", "планирование спринта", ["Олег", "Иван Петров"], 48 * 60 + 12, "ru", "done",
     SPRINT_SUMMARY, SPRINT_LINES, {}),
    # "Ждёт описания": recorded, the user chose "Later" in "What was the call about?".
    (1, 9, 12, "", "", [], 6 * 60 + 8, "", "recorded", None, None, {"info_pending": True}),
    (2, 17, 45, "studio", "съёмка для каталога", ["Екатерина Лебедева"], 31 * 60 + 4, "ru", "done",
     PHOTO_SUMMARY, PHOTO_LINES, {}),
    # Quiet for its first six minutes (the engine's measure): the card offers to trim it.
    (2, 14, 5, "acme", "договор с подрядчиком", ["Мария Соколова"], 65 * 60 + 20, "ru", "done",
     CONTRACT_SUMMARY, CONTRACT_LINES, {"silence": {"head": 372.0, "tail": 0.0}}),
    # Russian set, but the engine heard English (its language check): the card offers to transcribe it again.
    (2, 10, 30, "northwind", "онбординг Sarah", ["Sarah Miller"], 14 * 60 + 2, "ru", "done",
     ONBOARD_SUMMARY, ONBOARD_LINES, {"language_hint": {"set": "ru", "heard": "en"}}),
    (3, 16, 0, "acme", "ретро по релизу", ["Иван Петров", "Олег"], 52 * 60 + 30, "ru", "done",
     RETRO_SUMMARY, RETRO_LINES, {}),
    # "Без расшифровки": recorded, never transcribed ("Don't Transcribe").
    (3, 12, 20, "", "созвон с бухгалтерией", [], 9 * 60 + 15, "ru", "recorded", None, None, {}),
]


def speech_tracks(d: Path, lines, seconds):
    """mic.m4a (the user's lines) and system.m4a (everyone else) with `say` speech at the transcript times."""
    if not (shutil.which("say") and shutil.which("ffmpeg")):
        return False
    with tempfile.TemporaryDirectory() as tmp:
        parts = {"mic": [], "sys": []}
        for i, (sec, who, text) in enumerate(lines):
            voice = ("Milena" if who == ME else "Samantha" if who == "Sarah Miller" else "Daniel")
            aiff = Path(tmp) / f"{i}.aiff"
            r = subprocess.run(["say", "-v", voice, "-o", str(aiff), text], capture_output=True)
            if r.returncode != 0:
                r = subprocess.run(["say", "-o", str(aiff), text], capture_output=True)
                if r.returncode != 0:
                    return False
            parts["mic" if who == ME else "sys"].append((sec, aiff))
        for track, out in (("mic", "mic.m4a"), ("sys", "system.m4a")):
            items = parts[track]
            cmd = ["ffmpeg", "-y", "-loglevel", "error", "-f", "lavfi", "-t", str(seconds),
                   "-i", "anullsrc=r=22050:cl=mono"]
            for _, f in items:
                cmd += ["-i", str(f)]
            chains = [f"[{k + 1}:a]aresample=22050,aformat=channel_layouts=mono,adelay={sec * 1000}[a{k}]"
                      for k, (sec, _) in enumerate(items)]
            mix = "[0:a]" + "".join(f"[a{k}]" for k in range(len(items)))
            chains.append(f"{mix}amix=inputs={len(items) + 1}:duration=first:normalize=0[out]")
            cmd += ["-filter_complex", ";".join(chains), "-map", "[out]", "-c:a", "aac", "-b:a", "32k",
                    str(d / out)]
            if subprocess.run(cmd, capture_output=True).returncode != 0:
                return False
    return True


RATE = 8000  # Hz: plenty for a waveform and a listen, and keeps the m4a small


def phrase_bank(rng):
    """Speech-like phrases: voiced syllables (a few harmonics over a gliding pitch) under a syllable envelope."""
    bank = []
    for _ in range(16):
        out = array.array("h")
        base = rng.uniform(0.4, 0.9) * 32767
        f0 = rng.uniform(100, 230)
        phase = 0.0
        for _ in range(rng.randint(4, 16)):
            n = int(rng.uniform(0.1, 0.3) * RATE)
            amp = base * rng.uniform(0.35, 1.0)
            pitch = f0 * rng.uniform(0.85, 1.2)
            for i in range(n):
                env = math.sin(math.pi * i / n) ** 2
                phase += 2 * math.pi * pitch * (1 + 0.04 * math.sin(i / 300)) / RATE
                v = math.sin(phase) + 0.5 * math.sin(2 * phase) + 0.25 * math.sin(3 * phase) + rng.uniform(-0.3, 0.3)
                out.append(int(max(-32767, min(32767, amp * env * v / 2))))
            out.extend([0] * int(rng.uniform(0.02, 0.1) * RATE))
        bank.append(out)
    return bank


def synthetic_tracks(d: Path, seconds, head=0.0, tail=0.0, seed=0):
    """mic.m4a and system.m4a of exactly `seconds`: turn-taking talk between `head` and `seconds - tail`, near
    silence around it. AAC through /usr/bin/afconvert; False (and no files) when it is missing or fails."""
    afconvert = shutil.which("afconvert") or ("/usr/bin/afconvert" if Path("/usr/bin/afconvert").exists() else None)
    if not afconvert:
        return False
    rng = random.Random(seed)
    bank = phrase_bank(rng)
    # Turns: (start, end, mine), with short gaps between phrases and turns, and now and then a longer pause.
    turns, t, end = [], float(head), float(seconds - tail)
    while t < end - 1:
        length = rng.uniform(3, 18)
        turns.append((t, min(end, t + length), rng.random() < 0.4))
        t += length + (rng.uniform(3, 8) if rng.random() < 0.05 else rng.uniform(0.3, 1.2))
    floor = array.array("h", (rng.randint(-10, 10) for _ in range(RATE)))
    with tempfile.TemporaryDirectory() as tmp:
        for mine, out in ((True, "mic.m4a"), (False, "system.m4a")):
            track = floor * (int(seconds) + 1)
            del track[int(seconds * RATE):]
            for a, b, who in turns:
                if who != mine:
                    continue
                at = a
                while at < b:
                    ph = rng.choice(bank)
                    i = int(at * RATE)
                    piece = ph[:max(0, min(len(ph), int(b * RATE) - i))]
                    track[i:i + len(piece)] = piece
                    at += len(ph) / RATE + rng.uniform(0.15, 0.7)
            wav = Path(tmp) / "t.wav"
            with wave.open(str(wav), "wb") as w:
                w.setnchannels(1)
                w.setsampwidth(2)
                w.setframerate(RATE)
                w.writeframes(track.tobytes())
            r = subprocess.run([afconvert, "-f", "m4af", "-d", "aac", "-b", "16000", str(wav), str(d / out)],
                               capture_output=True)
            if r.returncode != 0:
                for f in ("mic.m4a", "system.m4a"):
                    (d / f).unlink(missing_ok=True)
                return False
    return True


for ago, hh, mm, profile, topic, names, secs, lang, status, summary, lines, extra in CALLS:
    d0 = day(ago)
    cid = f"{d0.isoformat()} {hh:02d}-{mm:02d}"
    title = t(PROFILES[profile]["title"]) if profile else ""
    topic, names, summary = t(topic), [t(x) for x in names], t(summary)
    say = [(sec, who, t(x)) for sec, who, x in lines] if lines else lines  # `who` stays ME: it picks the voice
    written = [(sec, t(who), x) for sec, who, x in say] if lines else lines
    if "notes" in extra:
        extra = {**extra, "notes": [{**n, "text": t(n["text"])} for n in extra["notes"]]}
    name = " · ".join(x for x in [cid, title, topic, ", ".join(names)] if x)
    d = calls / name
    d.mkdir()
    real = with_audio and lines is BILLING_LINES and speech_tracks(d, say, secs)
    if with_audio and not real and any(lines is x for x in (BILLING_LINES, CONTRACT_LINES)):
        quiet = extra.get("silence", {})
        real = synthetic_tracks(d, secs, quiet.get("head", 0.0), quiet.get("tail", 0.0), seed=secs)
    if not real:
        # Placeholder tracks of the right size, so the size is shown.
        (d / "mic.m4a").write_bytes(b"\0" * (secs * 8000))
        (d / "system.m4a").write_bytes(b"\0" * (secs * 9000))
    call = {"schema": 1, "id": cid, "created_at": utc(d0, hh, mm), "status": status,
            "audio": {"mic_start": 0.0, "system_start": 0.0, "mic_seconds": float(secs), "system_seconds": float(secs)},
            "profile": profile, "names": names, "topic": topic, "terms": "", "languages": lang,
            "summary": summary is not None}
    if status == "done":
        call["engine"] = {"version": "demo", "model": "turbo"}
    call.update(extra)
    (d / "call.json").write_text(json.dumps(call, ensure_ascii=False, indent=2))
    if summary:
        (d / "summary.md").write_text(summary + "\n")
    if lines:
        marked = {i for i, (s, _, _) in enumerate(written) if s in {int(m) for m in extra.get("marks", [])}}
        people = list(dict.fromkeys(w for _, w, _ in written))
        head = f"# Звонок {cid}" + (f" · {title}" if title else "") + (f" · {topic}" if topic else "")
        md = [head, "", f"Длительность: {stamp(secs)} · Участники: {', '.join(people)}", ""]
        if summary:
            md += [summary, "", "---", "", "## Расшифровка", ""]
        md += [f"**[{stamp(s)}] {w}:** {x}{' ⭐' if i in marked else ''}\n" for i, (s, w, x) in enumerate(written)]
        (d / "transcript.txt").write_text("\n".join(f"[{stamp(s)}] {w}: {x}" for s, w, x in written) + "\n")
        # Written last: newer than summary.md, as after a transcript edit ("Саммари устарело").
        (d / "transcript.md").write_text("\n".join(md))

# Voice prints: the user's own (Аня) and Sarah Miller saved; Tom Baker is not, so billing webhooks asks
# "Подписи верные?". Schema: docs/CONTRACT.md section 6 (the embedding is a placeholder).
VOICES = [
    {"id": "a1b2c3d4e5f60718293a4b5c6d7e8f90", "name": t(ME), "profile": "", "me": True, "seconds": 48.0,
     "updated_at": utc(day(0), 9, 0)},
    {"id": "0f1e2d3c4b5a69788796a5b4c3d2e1f0", "name": "Sarah Miller", "profile": "", "me": False, "seconds": 36.5,
     "updated_at": utc(day(2), 10, 50)},
]
for v in VOICES:
    f = eng / "voices" / f"{v['id']}.json"
    f.write_text(json.dumps({"schema": 1, **v, "embedding": [0.0] * 256}, ensure_ascii=False))
    os.chmod(f, 0o600)

print(root)
