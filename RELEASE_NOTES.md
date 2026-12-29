# Orfen 0.9.2-beta SYNTAX

## Русский

### Изменения

- В обычном чате и Development доступны несколько независимых API-участников. У каждого участника свои модель, параметры генерации, состояние подключения, участие, статистика и стабильный `ParticipantId`. Можно использовать одинаковые модели и сочетать облачных участников с локальным GGUF.
- Существующие профили сохраняют основного API-участника и его параметры; дополнительные настройки участников хранятся отдельно. Новые API-провайдеры не добавлялись.
- Участники получают сохраняемые автоматические имена; пользовательское имя можно задать отдельно. Экземпляры одинаковой модели различаются числовым суффиксом. Перестановка и удаление соседнего участника не меняют сохранённые имена и исторические подписи.
- Development сохраняет исходную постановку, уточнения пользователя, согласованный план и актуальный прогресс в контексте задачи. Сокращённые команды продолжения не заменяют задание; handoff сохраняет авторство и ссылки на результаты операций.
- GPT-5.6 Luna использует Responses API в обычном чате и Development с поддержкой reasoning и последовательных вызовов инструментов.
- Исправлено закрытие списка API-моделей при асинхронном обновлении каталога. Редактор имени сохраняет ввод, фокус и позицию курсора при обновлении состояния интерфейса.

### Проверка

Автоматические Personal/Public проверки включают миграцию профилей, нескольких API-участников, авторство, порядок, handoff, отмену, доступ к истории операций и UI-проверки. Владелец подтвердил работу двух API-участников в Development и GPT-5.6 Luna в обычном чате. Передача реальной задачи между API и GGUF отдельно не подтверждалась; этот маршрут проверен синтетически.

## Beta limitations

- Ручная проверка всех переходов MODEL-STATE не завершена.
- Поведение реальных моделей в смешанном API/GGUF handoff не проверено; совместимость вызовов инструментов зависит от модели и её шаблона.
- Контекстный каталог GPT-5.6 Luna использует резервную оценку 128 000 токенов, тогда как документация модели указывает 1 050 000; это расхождение не исправлено в данном выпуске.
- Q8 KV остаётся экспериментальным: сравнительная оценка качества и производительности на реальной модели не завершена.
- Практические измерения CPU-калибратора ограничены небольшой аппаратной выборкой. Проверка планировщика RAM подтверждена на одной конфигурации и не задаёт универсальную гарантию пикового потребления.
- Ограничение рабочей папкой реализовано проверками Orfen; дочерние процессы не получают отдельную системную песочницу Windows.
- Общего действия сброса всех параметров к заводским значениям нет.

Personal включает голосовые функции. Public не содержит подсистему речи. Модели GGUF поставляются отдельно. Запросы к облачному API передаются провайдеру и могут тарифицироваться.

## English

### Changes

- Ordinary chat and Development support multiple independent API participants. Each participant has its own model, generation settings, connection state, participation, statistics and stable `ParticipantId`. Identical models can be used, and cloud participants can be combined with local GGUF.
- Existing profiles retain the primary API participant and its settings; additional participant settings are stored independently. No API providers were added.
- Participants have persisted automatic names and optional user-assigned names. Instances of the same model receive distinct numeric suffixes. Reordering or removing another participant does not change saved names or historical labels.
- Development preserves the original task, user clarifications, agreed plan and current progress in task context. Short continuation commands do not replace the task; handoff retains authorship and references to operation results.
- GPT-5.6 Luna uses the Responses API in ordinary chat and Development, including reasoning and sequential tool calls.
- Fixed API model pickers closing during asynchronous catalog refresh. Name editing retains draft text, focus and caret position during UI state updates.

### Verification

Personal and Public automated checks cover profile migration, multiple API participants, authorship, ordering, handoff, cancellation, operation-history lookup and UI behavior. The owner confirmed two API participants in Development and GPT-5.6 Luna in ordinary chat. Real API/GGUF handoff was not separately confirmed; that route was checked synthetically.

## Beta limitations

- Manual verification of every MODEL-STATE transition is incomplete.
- Real-model behavior in mixed API/GGUF handoffs has not been validated; tool-call compatibility depends on each model and its template.
- The GPT-5.6 Luna context catalog uses a 128,000-token fallback, while the model documentation lists 1,050,000; this discrepancy is not fixed in this release.
- Q8 KV remains experimental; comparative quality and performance testing with a real model is incomplete.
- Practical CPU-calibration measurements cover a limited hardware sample. The RAM planner was confirmed on one configuration and does not provide a universal peak-memory guarantee.
- Workspace restriction uses Orfen-level checks; child processes do not receive a separate Windows security sandbox.
- There is no application-wide reset-to-factory-settings action.

Personal includes voice features. Public excludes the speech subsystem. GGUF models are supplied separately. Cloud API requests are sent to the provider and may incur charges.
