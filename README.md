# Daily Planner — C# / WPF

Windows-застосунок на C# (.NET 8), WPF та SQLite. Темне напівпрозоре вікно, рожеві й шавлієві акценти, введення справ із часом та пріоритетом, завершення справ і перегляд історії за датами.

## Запуск

Завантажте `DailyPlanner.exe` і відкрийте його. Це автономна збірка Windows x64: .NET окремо встановлювати не потрібно.

Дані зберігаються у `%LOCALAPPDATA%\DailyPlanner\<ідентифікатор папки програми>\planner.db`. Інша папка програми має власну базу. Оновлення в тій самій папці зберігає історію. База та особисті записи не входять у репозиторій. Для незалежної нової копії розмістіть програму в окремій папці.

## Розробка у Visual Studio

Відкрийте `DailyPlanner.csproj` у Visual Studio 2022 з компонентами розробки класичних застосунків .NET або використайте .NET 8 SDK:

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

Поточний календар показує справи картками у порядку часу. Автоматичне планування, перетягування блоків і шкала годин ще потребують перенесення з попередньої версії.
