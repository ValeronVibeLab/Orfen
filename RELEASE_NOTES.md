# Project Orfen 0.7.0-beta — SYMBIOSIS

**Intelligence evolves.** Developed by ValeronVibeLab.

## Русский

Изменения относительно 0.6.1-beta.

- Единая панель настроек моделей, загрузки, генерации, контекста, памяти и агента. В Personal здесь также доступны озвучивание и настройки отображения.
- Чистый режим позволяет вести диалог без пользовательских инструкций, памяти и агентных инструментов. Параметры модели, история и диагностика остаются доступны.
- Рабочая память привязана к задаче. Можно создавать, переключать и архивировать задачи, читать сохранённую память и восстанавливать её между запусками.
- Раздельные лимиты истории и рабочего контекста помогают управлять объёмом запросов. Полные результаты операций сохраняются и доступны через поиск по истории.
- Улучшены учёт токенов, частичная доставка больших результатов и диагностика контекста. Для поддерживаемых моделей Responses доступны явные границы кеширования.
- Уточнена обработка незавершённых вызовов инструментов и причин остановки. Обновлён локальный движок llama.cpp до b13548.
- Обновлено оформление панели настроек, ползунков и переключателей разработки.

Модели поставляются отдельно. Поддержка инструментов зависит от модели и её шаблона. Public не содержит голосовую подсистему и пользовательские профили.

## English

Changes since 0.6.1-beta.

- A unified settings panel for models, loading, generation, context, memory and the agent. Personal also includes speech and display settings.
- Clean Mode supports chat without user instructions, memory or agent tools. Model settings, history and diagnostics remain available.
- Task-scoped working memory supports creating, switching and archiving tasks, reading saved memory and restoring it across restarts.
- Separate history and working-context limits help manage request size. Full operation results remain available through history search.
- Improved token accounting, partial delivery of large results and context diagnostics. Explicit cache boundaries are available for supported Responses models.
- Improved handling of incomplete tool calls and stop reasons. The local llama.cpp engine is updated to b13548.
- Refined settings, sliders and development controls.

Models are supplied separately. Tool support depends on the model and its template. Public excludes voice components and user profiles.
