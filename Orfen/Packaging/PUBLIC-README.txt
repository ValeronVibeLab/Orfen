Project Orfen 0.9.2-beta — SYNTAX — Public

Русский
Windows 10/11 x64. Для нативного движка нужен Microsoft Visual C++ 2015–2022 x64 Redistributable:
https://aka.ms/vc14/vc_redist.x64.exe
Распакуйте архив в отдельную папку и запустите Orfen.exe.
Выберите свой файл GGUF, настройте контекст при необходимости и нажмите «Загрузить».
Модели поставляются отдельно. Для локального запуска не нужны .NET SDK, Python, Git или CUDA Toolkit.
Для облачных моделей выберите OpenAI API, настройте OPENAI_API_KEY в окружении Windows и перезапустите программу. Обновите список моделей и подключите доступную модель. Можно добавить несколько независимых API-участников с отдельными настройками. Запросы к облачной модели передаются провайдеру и могут тарифицироваться.
Режим разработки, инструменты агента, контекст и мониторинг доступны. В чате и Development можно использовать несколько независимых API-участников; их настройки и отображаемые имена сохраняются отдельно. Development сохраняет постановку задачи и прогресс при передаче между участниками. Настройки модели и агента собраны в единой панели. Чистый режим отключает пользовательские инструкции и дополнительные механизмы агента. Синтез и распознавание речи в Public отсутствуют. История и настройки хранятся локально в %LocalAppData%\Orfen или в portable-профиле при его включении.
Скорость и доступный контекст зависят от модели и памяти. Совместимость вызовов инструментов зависит от модели и её шаблона.

English
Windows 10/11 x64. The native engine requires the Microsoft Visual C++ 2015–2022 x64 Redistributable:
https://aka.ms/vc14/vc_redist.x64.exe
Extract into a new folder and run Orfen.exe. Select your own GGUF file, adjust context if needed and click Load.
Models are supplied separately. Local operation does not require the .NET SDK, Python, Git or CUDA Toolkit.
For cloud models, select OpenAI API, configure OPENAI_API_KEY in the Windows environment and restart the app. Refresh the model list and connect an available model. Multiple independent API participants can be added with their own settings. Cloud requests are sent to the provider and may incur charges.
Development mode, agent tools, context inspection and monitoring are available. Chat and Development support multiple independent API participants with separately saved settings and display names. Development preserves task instructions and progress across participant handoffs. Model and agent settings are in a unified panel. Clean Mode disables user instructions and additional agent mechanisms. Public excludes speech synthesis and recognition. History and settings are stored locally under %LocalAppData%\Orfen, or in the portable profile when enabled.
Speed and context depend on model size and available memory. Tool-call compatibility depends on the model and its chat template.
