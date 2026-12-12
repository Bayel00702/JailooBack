# Этап 6A — данные услуг в корзине и брони

Что меняется:
- В позиции услуги (booking_items) сохраняются: дата, время, место встречи, направление (трансфер), число человек.
- Дата услуги — в пределах проживания включительно (день заезда и день выезда разрешены).
- Время обязательно для трансфера, экскурсии и конной прогулки; место встречи и направление — только для трансфера.
- Каждая строка услуги в запросе — отдельная позиция (трансфер туда и обратно = две строки; одинаковые услуги больше не склеиваются).
- «За человека» считается по числу людей этой услуги (`people`, по умолчанию — все гости), а не по всем гостям брони.
- Новая единица цены `per_hour` (за час): цена × `quantity` (часы). `per_group` — за машину/группу целиком.
- Детали видны гостю, партнёру (водитель/гид видит дату, время, место, людей), админу, а также в Telegram и письмах.
- Заодно: убрано предупреждение ASPDEPR005 в Program.cs и два xUnit-предупреждения в тестах.

## Установка
```powershell
cd C:\Users\user\Desktop\Jailoo
$tmp = "$env:TEMP\j6a"; Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive "$HOME\Downloads\Jailoo-stage6a-patch.zip" $tmp
Copy-Item "$tmp\*" "." -Recurse -Force
dotnet build
dotnet test
```
Если папка патча оказалась внутри проекта — удалите её до сборки.

## Миграция БД (после успешной сборки)
```powershell
dotnet ef migrations add AddServiceBookingDetails -p src/Jailoo.Infrastructure -s src/Jailoo.Api -o Persistence/Migrations
dotnet ef database update -p src/Jailoo.Infrastructure -s src/Jailoo.Api
```
Миграция только добавляет nullable-колонки и проверку `people >= 1` — существующие брони не затрагиваются.
Проверьте, что в сгенерированной миграции нет лишних DROP/удалений (должны быть AddColumn × 5 и AddCheckConstraint).

## Формат запроса (quote и создание брони)
```json
"services": [
  { "serviceId": "...", "date": "2027-07-14", "time": "10:30", "meetingPoint": "Аэропорт Манас", "direction": "arrival", "people": 3 },
  { "serviceId": "...", "date": "2027-07-16", "time": "12:00", "meetingPoint": "Кол-Тор, у ресепшена", "direction": "departure", "people": 3 }
]
```
`quantity` нужен только для `per_item` и `per_hour`. В ответе строки услуг содержат `serviceTime`, `meetingPoint`, `direction`, `people`;
`dateFrom` строки = дата услуги.

## Важно для фронта
Поле `date` теперь обязательно для каждой услуги — старые запросы без него вернут 400 `service_date_required`.

Кыргызские тексты ошибок требуют проверки носителем.
