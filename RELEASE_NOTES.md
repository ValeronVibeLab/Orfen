# Orfen 0.9.0-beta SYNTAX

## Русский

SYNTAX — обновление Orfen после 0.8.2-beta METAMORPH.

### Изменения

- Упорядоченное участие моделей в общем диалоге: для готовых API- и GGUF-участников можно отдельно управлять участием, сохраняя идентичность и порядок.
- В режиме разработки панель показывает общий ход задачи, сохраняет действия и сведения о файлах при передаче между участниками и указывает автора записей.
- Граница выбранной истории сохраняется между запросами и сдвигается при переполнении с резервом, чтобы реже вытеснять уже обработанный контекст.
- Планировщик GGUF учитывает оценку резидентности лениво отображаемых весов. Auto подбирает контекст по оценке памяти; Manual сохраняет заданный размер и проверяет допустимость запуска.
- Для локальных GGUF добавлена калибровка CPU с отдельной оценкой обработки контекста и генерации. Рекомендации можно применить отдельно; калибровка не меняет профиль без действия пользователя.
- Профили GGUF могут задавать форматы K/V кэша. F16 остаётся стандартным вариантом; Q8_0 доступен как экспериментальная настройка.
- `SettingsSnapshot.json` отражает настройки приложения в одностороннем режиме и обновляется после их сохранения. Новые профили поддерживаемых GGUF-моделей по умолчанию используют Thinking Off.

### Ограничения beta

- Q8 KV имеет экспериментальный статус. Сравнительная проверка качества и производительности на реальной модели не завершена; результаты для Q8 не заявляются.
- Передача задач между реальными моделями не прошла ручную сквозную приёмку. Автоматические синтетические проверки не подтверждают поведение каждой модели и шаблона.
- Ручная проверка всех переходов состояний моделей не завершена.
- Практические измерения CPU-калибратора ограничены небольшой аппаратной выборкой; рекомендуемые параметры могут отличаться на других CPU.
- Проверка Auto-планировщика памяти подтверждена владельцем на одной конфигурации модели и компьютера. Она не устанавливает универсальную гарантию пикового потребления RAM.
- Ограничение рабочей папкой реализовано проверками Orfen; дочерние процессы не получают отдельную системную песочницу Windows.
- В приложении нет общего действия сброса всех параметров к заводским значениям.

Personal содержит голосовые функции. Public не включает подсистему речи. Модели GGUF поставляются отдельно. Запросы к облачному API передаются провайдеру и могут тарифицироваться.

## English

SYNTAX updates Orfen after 0.8.2-beta METAMORPH.

### Changes

- Ordered participation in shared conversations: ready API and GGUF participants can be enabled independently while retaining stable identity and order.
- In Development mode, the task panel presents a shared task feed, retains actions and file information across participant handoffs, and attributes entries to their authors.
- The selected history boundary persists between requests and advances with reserved headroom when the history exceeds its budget, reducing repeated eviction of already processed context.
- The GGUF planner accounts for estimated residency of lazily mapped weights. Auto selects context from the memory estimate; Manual keeps the requested size and checks whether loading is admissible.
- Local GGUF profiles support CPU calibration with separate context-processing and generation measurements. Applying a recommendation is a separate user action; calibration does not silently change a profile.
- Local GGUF profiles can select K/V cache formats. F16 remains the standard choice; Q8_0 is available as an experimental setting.
- `SettingsSnapshot.json` is a one-way view of application settings and refreshes after settings are saved. New profiles for supported GGUF models default to Thinking Off.

### Beta limitations

- Q8 KV is experimental. Comparative quality and performance validation with a real model is incomplete; no Q8 benchmark claim is made.
- Real-model task handoff has not received end-to-end manual acceptance. Synthetic automated checks do not establish behavior for every model and template.
- Manual verification of every model-state transition is incomplete.
- Practical CPU-calibration measurements cover a limited hardware sample; recommendations may differ on other CPUs.
- The owner confirmed the Auto memory planner on one model and computer configuration. This does not establish a universal peak-RAM guarantee.
- Workspace restriction uses Orfen-level checks; child processes do not receive a separate Windows security sandbox.
- The application has no single action to reset all settings to factory values.

Personal includes voice features. Public excludes the speech subsystem. GGUF models are supplied separately. Cloud API requests are sent to the provider and may incur charges.
