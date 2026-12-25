# Orfen 0.8.0-beta METAMORPH

## Русский

### Чат и Markdown

- Ответы отображаются с форматированием Markdown, включая таблицы, ссылки и блоки программного кода. Для поддерживаемых языков доступна подсветка синтаксиса; код можно копировать отдельно.
- Форматирование применяется во время потоковой генерации. Автопрокрутка следует за ответом у нижнего края и сохраняет ручную прокрутку истории.
- Добавлены поиск по текущему диалогу, экспорт в Markdown, редактирование пользовательского сообщения, повторная генерация и удаление сообщений. Изменение истории ограничено обычным чатом, чтобы не рассогласовать состояние агентных и совместных сессий.

### Настройки и диагностика

- Настройки, мониторинг и журналы открываются в области чата. При закрытии возвращается текущий диалог.
- Расширен просмотр контекста и доступных компонентов памяти; общие инструкции и инструкции текущего чата можно редактировать в настройках.
- Улучшены сведения о моделях, авторстве сообщений и статистике ответов в совместном диалоге.

### Совместимость и ограничения

- Personal сохраняет голосовые функции. Public не включает голосовую подсистему.
- Модели распространяются отдельно. Для OpenAI API требуется собственная конфигурация доступа; запросы передаются провайдеру и могут тарифицироваться.
- Встроенные действия изменения истории предназначены для обычного чата. Они не повторяют инструментальные операции агентного режима.

## English

### Chat and Markdown

- Replies render Markdown, including tables, links and code blocks. Supported languages receive syntax highlighting, and code blocks can be copied separately.
- Formatting is applied during streaming. Auto-scroll follows the response at the bottom while preserving manual history browsing.
- The current conversation supports search and Markdown export, plus editing a user message, regenerating a reply and deleting messages. History mutations are limited to regular chat to avoid desynchronizing agent and joint-session state.

### Settings and diagnostics

- Settings, monitoring and logs open in the conversation area. Closing a panel returns to the current conversation.
- Context inspection and available memory components are expanded; shared and current-chat instructions can be edited in settings.
- Model information, message authorship and joint-chat response statistics are improved.

### Compatibility and limitations

- Personal retains voice features. Public does not include the voice subsystem.
- Models are distributed separately. OpenAI API requires the user's own access configuration; requests are sent to the provider and may incur charges.
- History-editing actions are intended for regular chat. They do not replay agent tool operations.

