# WordQuest

**WordQuest** — офлайн-застосунок для вивчення іноземних слів методом інтервального повторення (модифікований SM-2) з елементами гейміфікації, міні-іграми та імпортом слів із текстів і книг. Десктопний застосунок для Windows на **WPF / .NET 8**, інтерфейс — українською.

> Версія **1.0** — робочий каркас (working scaffold): повна архітектура, база даних SQLite, усі основні екрани й сервіси, автоматичні тести.

## Документація

- 📄 [Технічне завдання (ТЗ)](docs/SPECIFICATION.md) — функціональні та нефункціональні вимоги, правила SM-2, гейміфікації, досягнень, міні-ігор, імпорту, схема БД, критерії приймання.
- 📘 [Інструкція користувача](docs/USER_GUIDE.md) — як встановити, налаштувати й користуватися застосунком, гарячі клавіші, поради та FAQ.

---

## Швидкий старт

### Вимоги

- Windows 10/11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (проєкт збирався також на .NET SDK 9.0.305 із цілями `net8.0` / `net8.0-windows`)

### Збірка, запуск, тести

```powershell
# Збірка всього рішення (0 попереджень, 0 помилок)
dotnet build WordQuest.sln

# Запуск застосунку
dotnet run --project src/WordQuest.UI/WordQuest.UI.csproj

# Тести (xUnit, FluentAssertions)
dotnet test tests/WordQuest.Tests/WordQuest.Tests.csproj

# Покриття коду (coverlet, XPlat Code Coverage)
dotnet test tests/WordQuest.Tests/WordQuest.Tests.csproj --collect:"XPlat Code Coverage"
```

Готовий exe після збірки: `src/WordQuest.UI/bin/Debug/net8.0-windows/WordQuest.exe`.

### Де зберігаються дані

| Що | Шлях |
|---|---|
| База даних SQLite | `%APPDATA%\WordQuest\wordquest.db` |
| Логи (Serilog) | `%APPDATA%\WordQuest\logs\` |
| Резервні копії БД | `%APPDATA%\WordQuest\backups\` |
| Експорт профілів | `%APPDATA%\WordQuest\exports\` |
| Користувацькі словники | `%APPDATA%\WordQuest\dictionaries\` |

**Портативний режим:** покладіть порожній файл `portable.flag` поруч із `WordQuest.exe` — дані зберігатимуться в підпапці `data\` біля exe.

Застосунок не використовує мережу, не має реєстрації й телеметрії. Профілі (можна створювати кілька) зберігаються локально.

---

## Можливості

### Навчання (SRS)
- Режими сесії: **Картки**, **Введення** (письмовий переклад), **Вибір** (4 варіанти), **Зі слуху** (аудіювання, TTS), **Навчання наперед** (перегляд без впливу на розклад і статистику).
- Оцінки: Знову / Важко / Добре / Легко; гарячі клавіші, скасування останньої відповіді (Undo), переривання сесії.
- Денні лімити: нові картки (10/день), повторення (100/день), денна ціль (30 карток).
- Навчальна доба починається о 04:00 (налаштовується) — нічні заняття зараховуються до попереднього дня.
- Повторення карток у стані «Вивчається» в межах однієї сесії (до 3 появ), черга, підсумок сесії.

### Алгоритм SM-2 (модифікований)
- Початкова легкість 2.5, межі 1.3–3.0; інтервал до 365 днів (усе налаштовується).
- **Знову** — скидання кроків навчання (1 хв → 10 хв → 1 день), штраф легкості.
- **Важко** — інтервал ×1.2, штраф легкості.
- **Добре** — інтервал ×EF.
- **Легко** — інтервал ×EF×1.3, бонус легкості.
- Розкид інтервалу ±5%; опція «повільна відповідь = Важко».
- Алгоритм ізольований за інтерфейсом `ISchedulingAlgorithm`.

### Гейміфікація
- XP: 10 за правильну відповідь, +20 за нове вивчене слово, +50 за виконання денної цілі, XP за міні-ігри.
- Множник серії: +5% за день, максимум +50%.
- Рівні 1–50; поріг рівня N: `round(100 × N^1.5)` накопиченого XP; кристали за новий рівень (25).
- Серії днів, заморозки серії (1 за кожні 7 днів серії, макс. 3, автоматично зберігаються при поверненні).
- **45 досягнень** (39 видимих + 6 прихованих), кристали за відкриття.
- **Магазин:** теми оформлення (Ліс, Океан, Захід сонця, Північ), аватари, заморозки серії.
- Гейміфікацію можна повністю вимкнути в налаштуваннях.
- XP не нараховується за повторні відповіді на ту саму картку в сесії та за занадто швидкі відповіді (< 300 мс).

### Міні-ігри
- **Блискавка** — 60 с, 4 варіанти перекладу (5 на складній), множник за серію правильних відповідей, штраф часом за помилку.
- **Пари** — пошук пар «слово — переклад» на полі 4×4 (8 пар) або 5×5 (12 пар + зірочка); помилки впливають на XP, є досягнення за швидке проходження (≤ 60 с).
- **Виживання** — 3 життя; щоразу після 10 правильних відповідей варіантів більшає (до 8), після 20 — режим письмового введення.
- Рекорди окремо для кожної гри та складності; результати впливають на розклад SRS із вагою 50% (налаштовується).
- Керування: цифри 1–4/1–5 (у «Виживанні» — до 1–8), Enter — підтвердити письмову відповідь, Esc — здатися; «Пари» — мишею. У навчанні: 1–4 — оцінки/варіанти, Пробіл — показати переклад, Enter — далі, Ctrl+Z — скасувати останню відповідь, Esc — перервати сесію.

### Імпорт слів із тексту та книг
- Джерела: вставлений текст, буфер обміну, файли **TXT, EPUB, FB2, PDF, DOCX**.
- Витягування тексту (HTML-теги, розділи книг, абзаци DOCX, текстовий шар PDF), сегментація на речення, лематизація, частота, ранг, частина мови, контекстне речення, транскрипція й переклад із локального словника (EN→UK).
- Фільтри: стоп-слова, власні назви, числа, вже відомі слова, мінімальна частота й довжина.
- Попередній перегляд кандидатів із вибором, збереження в наявну або нову колоду; джерело тексту зберігається.

### Статистика
- Зведення: точність, середній час відповіді, кількість повторень, вивчені слова, XP, рівень, серія, досягнення.
- Теплокарта активності, графіки за тиждень / місяць / рік.
- Прогноз навантаження повторень на найближчі дні (прострочені враховуються як «сьогодні»).

### Резервні копії та перенесення
- Автоматична щоденна копія БД (SQLite Online Backup API) з ротацією останніх N копій.
- Ручна копія БД.
- Експорт профілю в JSON (колоди, картки, розклад, журнал, статистика, ігри, досягнення, налаштування, джерела, теги) та імпорт в один файл як новий профіль.

### Інтерфейс
- Українська локалізація з правильними формами множини (`Pluralizer`: «1 слово, 2 слова, 5 слів»).
- 6 тем: Світла й Темна (безкоштовні), Ліс, Океан, Захід сонця, Північ (у магазині).
- Гарячі клавіші `Ctrl+1…9` для навігації (вимикаються); клавіатурне керування в навчанні й іграх.
- Спливні повідомлення (досягнення, новий рівень, денна ціль, заморозка), нагадування про навчання, звукові ефекти (синтезовані).
- Вікно масштабується від 900×600.

---

## Архітектура

```
WordQuest.sln
├── src/WordQuest.Domain          — чисті моделі, правила (без залежностей)
│   ├── Entities, Enums           — Profile, Deck, Card, CardSchedule, ReviewLog, DailyStat, GameResult, Source, Tag, Achievement
│   ├── Scheduling                — ISchedulingAlgorithm, Sm2SchedulingAlgorithm, SchedulingOptions, StudyDayCalculator
│   ├── Gamification              — LevelSystem, XpRules, StreakLogic, AchievementCatalog/Evaluator, ShopCatalog
│   └── Text                      — Pluralizer
├── src/WordQuest.Application     — сценарії використання, інтерфейси, події
│   ├── Abstractions              — репозиторії, IClock
│   ├── Events                    — EventBus і типи подій
│   ├── Study                     — StudySession, StudySessionService, AnswerChecker
│   ├── Services                  — ProfileService, SettingsService, DeckService, CardService, ImportService,
│   │                               GamificationService, AchievementService, ShopService, MiniGameService,
│   │                               StatisticsService, ProfileBackupService
│   └── Text                      — TextAbstractions (ILanguageToolsProvider, ILocalDictionaryProvider…)
├── src/WordQuest.Infrastructure  — реалізації для Windows/SQLite
│   ├── Data                      — Db, AppPaths, SqliteConnectionFactory, DatabaseInitializer, репозиторії (Dapper)
│   ├── Import                    — TextExtractors (TXT/EPUB/FB2/PDF/DOCX), TextAnalyzer, LanguageTools, LocalDictionary,
│   │                               вбудовані частотні списки, стоп-слова, глосарій
│   ├── Services                  — SystemClock, DatabaseBackupService
│   └── Speech                    — TtsService (System.Speech, локальні голоси Windows)
├── src/WordQuest.UI              — WPF-застосунок (MVVM, CommunityToolkit.Mvvm)
│   ├── ViewModels                — MainViewModel (оболонка/навігація) + 9 сторінок
│   ├── Views                     — Dashboard, Decks, Study, Games, Import, Achievements, Statistics, Shop, Settings
│   ├── Theme                     — ThemeManager (6 палітр)
│   ├── Services                  — AppSession, Navigation, KeyRouting, SoundService
│   └── Styles                    — Controls.xaml
└── tests/WordQuest.Tests         — xUnit + FluentAssertions
```

Залежності спрямовані всередину: `UI → Application → Domain`, `Infrastructure → Application → Domain`, `UI → Infrastructure` (лише композиція DI в `App.xaml.cs`).

### Ключові рішення

- **DI-корінь** — `App.xaml.cs`: Serilog (файловий стік), `AddWordQuestInfrastructure`, реєстрація сервісів і ViewModel-ів. Усі ViewModel — singleton, оновлюються через `IPageViewModel.OnActivated()`.
- **Навігація** — `MainViewModel` реалізує `INavigator`; сторінки зіставляються з DataTemplate у `App.xaml`. `AppSession` зберігає активний профіль і налаштування, сповіщає про зміни; після кожної зміни профіль перечитується з БД.
- **Репозиторії** — синхронні (локальна SQLite, швидкі операції), Dapper + `Microsoft.Data.Sqlite`, WAL, зовнішні ключі. `IClock` абстрагує час для тестованості.
- **Події** — легкий синхронний `EventBus` (`CardReviewedEvent`, `SessionCompletedEvent`, `GameFinishedEvent`, `DailyGoalCompletedEvent`, `AchievementUnlockedEvent`, `LevelUpEvent`, `StreakFreezeUsedEvent`, `FreezeEarnedEvent`).
- **Схема БД** (створюється/мігрується `DatabaseInitializer`): `Profile`, `Deck`, `Card`, `CardSchedule`, `ReviewLog`, `DailyStats`, `GameResult`, `Achievement`, `ProfileAchievement`, `ProfileMetric`, `Setting` (PK `ProfileId`+`Key`), `Source`, `Tag`, `CardTag`.
- **Розширення полів** понад базові таблиці ТЗ: `Profile.CurrentStreak/BestStreak/Freezes/LastGoalDay/LastGoalBonusDay`; `CardSchedule.LearningStep/LastReviewedAt/FirstLearnedAt`; `ReviewLog.ProfileId/XpAwarded`.
- **Налаштування** — JSON у таблиці `Setting` (`app.settings`) на профіль, з кешем і нормалізацією значень; куплені товари — `shop.owned`.
- **Скасування відповіді (Undo)** — знімок розкладу картки, журналу, денної статистики, метрик і полів гейміфікації профілю.
- **Досягнення** — 45 у каталозі (39 видимих + 6 прихованих: `night_owl`, `early_bird`, `comeback`, `freeze_used`, `marathon`, `shop_first`), метрики в `ProfileMetric`, перевірка через `AchievementEvaluator`/`AchievementService`.

---

## Тести та покриття

- **444 тести**, усі проходять: планувальник SM-2, навчальні сесії, перевірка відповідей, `Pluralizer`, аналіз тексту, екстрактори (TXT/EPUB/FB2/PDF/DOCX), рівні, XP, серії, досягнення, `GamificationService`, `AchievementService`, `ImportService`, `StatisticsService`, `ProfileBackupService`, інтеграційні тести репозиторіїв.
- Покриття (coverlet, line / branch):
  - `Sm2SchedulingAlgorithm`: **100% / 98.5%** (вимога ТЗ — ≥90% гілок)
  - `GamificationService`: **99.6% / 96.7%**
  - `AchievementService`: **100% / 94.7%**
  - `WordQuest.Domain` загалом: **99.5% / 98.4%**
  - `WordQuest.Application` загалом: **98.8% / 87.5%**
- Ручний/автоматизований smoke-тест UI (UIAutomation): відкриття вікна, обхід усіх 9 сторінок навігації, відсутність помилок у логах.

---

## Відомі обмеження версії 1.0

- **Лематизація** — евристична (правила для EN, DE, PL; для інших мов — загальний суфіксний підхід), не повноцінний морфологічний аналізатор. Вбудовані словники й частотні списки невеликі (демонстраційні); користувач може додати власні словники у `%APPDATA%\WordQuest\dictionaries`.
- **TTS** використовує встановлені в Windows голоси; якість і наявність голосу для потрібної мови залежать від ОС.
- **PDF** — витягується лише текстовий шар (без OCR для сканів).
- **Медіа карток** (зображення/аудіо) передбачені моделлю даних, але в UI v1.0 немає редактора вкладень.
- **Синхронізація між пристроями** відсутня (застосунок офлайн; для перенесення — експорт/імпорт профілю JSON або копія БД).
- **Локалізація** лише українська; інтерфейс не перекладається на інші мови.
- Автоматизоване UI-тестування обмежене smoke-обходом сторінок; сценарії окремих екранів перевірялися вручну.
