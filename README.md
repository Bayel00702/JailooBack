# Жайлоо — бэкенд (этапы 1–2 (основа, расчёты))

Стек: ASP.NET Core (.NET 10) · PostgreSQL · EF Core (Npgsql) · Serilog · Swagger. ТЗ: `ТЗ_бэкенд_Жайлоо.docx`.

## Запуск

```bash
# 1. Строка подключения — в User Secrets, не в appsettings
cd src/Jailoo.Api
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=jailoo;Username=postgres;Password=ВАШ_ПАРОЛЬ"

# 2. Первая миграция (из корня репозитория)
cd ../..
dotnet tool install --global dotnet-ef        # один раз
dotnet ef migrations add InitialCreate -p src/Jailoo.Infrastructure -s src/Jailoo.Api -o Persistence/Migrations

# 3. Запуск (в Development миграции и сидер применяются сами)
dotnet run --project src/Jailoo.Api
# Swagger: https://localhost:7100/swagger   Health: /health

# Тесты
dotnet test
```

## Структура
- `Jailoo.Domain` — сущности, enum'ы, `Money` (комиссия в целых сомах)
- `Jailoo.Application` — сервисы (Pricing, Availability, Booking, Payments — этапы 2–4)
- `Jailoo.Infrastructure` — EF Core, Identity, сидер
- `Jailoo.Api` — контроллеры, Program.cs
- `Jailoo.Tests` — xUnit

## Важно
- Защита от двойных броней — `EXCLUDE USING gist` на `booking_items` (расширение `btree_gist`), период — generated-колонка `period`.
- Enum'ы в БД — строки snake_case. Таблицы и колонки — snake_case.
- Диапазоны: `blocked_dates` и `booking_items` — `[date_from, date_to)` (date_to не включается); `rates` — оба конца включительно.
