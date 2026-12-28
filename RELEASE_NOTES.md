# Orfen 0.9.1-beta SYNTAX

## Русский

### Изменения

- Заводской лимит рабочего контекста API в режиме разработки увеличен с 8 192 до 65 536 токенов.
- Запрос по-прежнему ограничивается фактическим окном выбранной модели, обязательными инструкциями и схемами инструментов, а также резервом генерации. Значение 65 536 — верхняя граница рабочего контекста, а не обещание, что каждый запрос использует столько токенов.
- Профили без нового маркера мигрируются один раз: сохранённые значения API, отличные от прежнего заводского 8 192, сохраняются; 8 192 заменяется на 65 536. Старое явно выбранное значение 8 192 нельзя отличить от прежнего заводского значения, поэтому оно тоже обновится. Маркер записывается в профиль, чтобы последующий ручной выбор 8 192 сохранялся при следующих запусках.
- Лимит истории остаётся 8 192; заводской лимит рабочего контекста GGUF остаётся 32 768.

### Проверка и границы

Выпуск не меняет провайдеров, API-ключи, модельные профили или локальное выполнение GGUF. Изменение не является обещанием производительности и не включает результаты реальных запросов к платному API. Состояние Q8 KV остаётся экспериментальным согласно 0.9.0-beta SYNTAX.

## English

### Changes

- The factory API Development working-context limit increases from 8,192 to 65,536 tokens.
- Requests remain bounded by the selected model's actual context window, required instructions and tool schemas, and the generation reserve. 65,536 is a ceiling, not a promise that every request will use that many tokens.
- Profiles without the new migration marker are upgraded once: saved API values other than the former factory value of 8,192 are retained; 8,192 becomes 65,536. An old explicit choice of 8,192 cannot be distinguished from the former factory default, so it is upgraded too. The marker keeps a later manual choice of 8,192 on subsequent launches.
- The history limit remains 8,192; the factory GGUF working-context limit remains 32,768.

### Verification scope

This update does not change providers, API-key handling, model profiles or local GGUF execution. It makes no performance claim and includes no real paid API request. Q8 KV remains experimental as in 0.9.0-beta SYNTAX.
