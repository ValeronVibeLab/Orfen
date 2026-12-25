# Orfen 0.8.1-beta METAMORPH

## Русский

Исправительное обновление METAMORPH.

- Исправлено потоковое отображение текста и Markdown. Новые фрагменты больше не вызывают периодическую полную перестройку незавершённого блока; завершённые блоки сохраняются, а итоговая высота сообщения соответствует потоковому представлению.
- Исправлена сборка Public из общего каталога зависимостей: сборщик автоматически проверяет SHA-256 и изолирует закреплённые 26 файлов llama runtime.

## English

A corrective METAMORPH update.

- Fixed streaming text and Markdown rendering. Incoming fragments no longer trigger periodic full rebuilds of the unfinished block; completed blocks are preserved, and final message height matches the streamed layout.
- Fixed Public builds from a combined dependency bundle: the build automatically verifies SHA-256 and isolates the pinned 26 llama runtime files.
