# Daily Planner — Windows app

Native Windows desktop planner in C++ (Win32) with SQLite history. Each downloaded copy keeps its own database under `%LOCALAPPDATA%\DailyPlanner\<copy-id>\planner.db`. Plans remain available for past dates within that copy. Database files and notes are excluded from Git.

## Build in Visual Studio 2022

Install the **Desktop development with C++** workload and CMake tools. Open this repository folder in Visual Studio. Choose x64 and build `CalendarDesktop`. On first configure CMake downloads the official SQLite amalgamation and compiles it into the app.

The current desktop build supports date selection, tasks/meetings with time ranges and priority, completion, deletion, and a persistent local database.

