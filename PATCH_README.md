# Патч: этап 5A (кабинет хозяина)

Новых таблиц нет, миграция не нужна.

## Установка (из корня проекта Jailoo-stage1-2)

    $zip = "$env:USERPROFILE\Downloads\Jailoo-stage5a-patch.zip"
    $tmp = Join-Path $env:TEMP "jailoo-5a"
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Expand-Archive -Path $zip -DestinationPath $tmp -Force
    Copy-Item -Path "$tmp\*" -Destination "." -Recurse -Force
    Remove-Item $tmp -Recurse -Force
    dotnet build
    dotnet test
    dotnet run --project src/Jailoo.Api

## Что внутри (все методы — роль partner, префикс /api/v1/partner)
- GET me — профиль хозяина (комиссия, привязан ли Telegram)
- GET bookings?status=&from=&to=&page=&pageSize= — мои брони (неоплаченные не показываются)
- GET bookings/{id} — детали: мои позиции, комиссия, сколько гость доплатит на месте
- GET properties, POST properties, PUT properties/{id} — объекты (новый объект скрыт до проверки админом)
- POST properties/{id}/units, PUT units/{id} — юниты (номера, юрты)
- GET/POST units/{id}/rates, DELETE rates/{rateId} — сезонные тарифы
- GET/POST units/{id}/blocks, DELETE blocks/{blockId} — закрытие дат (нельзя поверх брони/удержания)
- GET units/{id}/occupancy?from=&to= — календарь занятости (бронь / удержание / закрыто)
- GET services, POST services, PUT services/{id} — услуги (питание, трансфер, туры...)
