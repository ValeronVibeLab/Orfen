# Project Orfen 0.9.0-beta — SYNTAX

<img src="Orfen/Assets/OrfenIcon.png" width="64" height="64" alt="Orfen symbol">

**Intelligence evolves.** Developed by ValeronVibeLab.

## Русский

Приложение для Windows 10/11 x64 поддерживает локальные GGUF и OpenAI API. Доступны чат, режим разработки, инструменты, контекст и мониторинг. Голосовая подсистема в Public отсутствует.

Установите Microsoft Visual C++ 2015–2022 x64 Redistributable для нативного движка. Распакуйте portable-архив, запустите `Orfen.exe`, выберите собственную GGUF и загрузите её. Для OpenAI API настройте `OPENAI_API_KEY` в окружении Windows, перезапустите приложение, обновите список моделей и подключите доступную модель. Облачные запросы передаются провайдеру.

Подробности находятся в README.txt бинарной сборки. Модели распространяются отдельно. Доступный контекст зависит от памяти. Вызовы инструментов требуют совместимого шаблона модели.

Для сборки исходников установите .NET SDK 10.0.401. Получите закреплённый runtime по [инструкции](DEPENDENCIES.md) и выполните

```powershell
& ./Orfen/Packaging/Install-OrfenPublicRuntime.ps1
$output = Join-Path $env:TEMP ('Orfen-Public-' + [guid]::NewGuid().ToString('N'))
& ./Orfen/Packaging/Build-Orfen.ps1 -OutputPath $output
& ./Orfen/Packaging/Test-Orfen.ps1 -BuildPath $output
```

For a combined development dependency directory, pass `-DependencyRoot <path>` to `Build-Orfen.ps1`. The script selects and verifies the pinned Public runtime automatically; do not copy the files manually.

## English

The Windows 10/11 x64 app supports local GGUF and OpenAI API models, chat, development tools, context inspection and monitoring. Public excludes the voice subsystem.

Install Microsoft Visual C++ 2015–2022 x64 Redistributable for the native engine. Extract the portable archive, run `Orfen.exe`, select your own GGUF and load it. For OpenAI API, configure `OPENAI_API_KEY` in the Windows environment, restart the app, refresh the model list and connect an available model. Cloud requests go to the provider.

See README.txt in the binary package for details. Models are supplied separately. Available context depends on memory. Tool calls require a compatible model template.

Build with .NET SDK 10.0.401. Obtain the pinned runtime using [Dependencies](DEPENDENCIES.md), then run the PowerShell commands above.

See LICENSE and THIRD_PARTY_NOTICES.md for licensing. User data is stored locally. Keep models and profiles outside the source tree.

Release details and beta limitations are in [RELEASE_NOTES.md](RELEASE_NOTES.md).

## SYNTAX 0.9.0-beta

This beta adds ordered multi-model participation, shared task history in Development, persistent context-window boundaries, optional per-model KV-cache formats, adaptive CPU calibration, and memory-aware automatic context selection. Q8 KV remains experimental; see RELEASE_NOTES.md for verification limits.
## METAMORPH 0.8.2-beta

Русский: в чате доступны форматирование Markdown, таблицы, ссылки и подсветка синтаксиса в блоках кода. Потоковая отрисовка сохраняет завершённые блоки, а финальная высота сообщения соответствует потоковому представлению. Добавлены поиск по текущему диалогу, экспорт в Markdown и действия редактирования, повторной генерации и удаления сообщений в обычном чате. Настройки, мониторинг и логи можно просматривать в области диалога. Расширены просмотр контекста и редактирование инструкций; улучшены порядок участников совместного чата, авторство и статистика ответов.

English: chat supports Markdown, tables, links and syntax highlighting in code blocks. Streaming rendering preserves completed blocks and aligns final message height with the live layout. Conversation search, Markdown export, and edit, regenerate and delete actions are available in regular chat. Settings, monitoring and logs can be viewed in the conversation area. Context inspection and instruction editing are expanded; joint-chat ordering, authorship and response statistics are improved.

## SYMBIOSIS 0.7.0

Русский: единая панель настроек, чистый режим, память задач и раздельные лимиты истории и рабочего контекста. Улучшены учёт токенов, доставка результатов и диагностика. Обновлён llama.cpp до b13548.

English: unified settings, Clean Mode, task memory and separate history and working-context limits. Token accounting, result delivery and diagnostics are improved. llama.cpp is updated to b13548.

## Previous release — MUTAGEN 0.5.1

Русский: исправлены запросы OpenAI API для моделей без поддержки reasoning_effort и обозначения облачных событий. Добавлен выбор глубины рассуждений для поддерживаемых моделей. Уточнено оформление облачной модели, панели чатов, перехода вниз и информационного блока разработки.

English: fixed OpenAI API requests for models without reasoning_effort support and corrected cloud event labels. Supported models offer reasoning effort selection. Refined the cloud model field, chat sidebar, jump-to-bottom button and development status panel.


## RECOMBINANT 0.6.1

Fixed an issue where a confirmation dialog could restore to an invalid 2×2 pixel size, blocking the main application window and making Orfen appear unresponsive.

## RECOMBINANT 0.6.0

Live and Archive monitoring cover Overview, Performance, Context and Diagnostics. The main footer groups resource, context and generation metrics. Dark tables, charts and navigation follow the Orfen visual standards. Existing profiles migrate without overwriting a destination profile.
