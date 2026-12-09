# Этап 5B — кабинет администратора

Всё под ролью `admin`, префикс `/api/v1/admin`. Каждое изменение пишется в `audit_logs`.

## Что добавлено
| Метод и путь | Назначение |
|---|---|
| GET `/partners?status&q&page&pageSize` | список хозяев |
| POST `/partners` `{phone, displayName, commissionRateBp?}` | завести хозяина (пользователь создаётся, если нет) |
| PUT `/partners/{id}` | имя, статус (pending/active/blocked), комиссия 0–3000 б.п., льготная ставка `introRateBp`+`introUntil`, `clearIntro` |
| GET `/properties?published&verified&partnerId&q` | объекты для модерации |
| POST `/properties/{id}/moderate` `{isPublished?, verified?}` | публикация (нужен активный партнёр и юнит с ценой), «проверено» |
| GET `/bookings?status&from&to&q&partnerId` | поиск броней (код, телефон, имя) |
| GET `/bookings/{id}` | позиции, платежи (включая возвраты), журнал статусов |
| POST `/payouts/generate` | выплаты по завершённым броням с полной оплатой; повтор дублей не создаёт |
| GET `/payouts?status&partnerId` | список выплат |
| POST `/payouts/{id}/status` `{status}` | planned→sent/failed, failed→planned/sent; sent — финал |
| GET/POST `/promo-codes`, POST `/promo-codes/{id}/disable` | промокоды (1–50%, код A-Z0-9_-, 3–32 символа) |
| GET `/reports/summary?from&to` | сводка по броням, деньгам, комиссии, выплатам, топ-10 хозяев |

## Установка (PowerShell, из папки проекта)
```powershell
$tmp = Join-Path $env:TEMP "jailoo5b"
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive "$HOME\Downloads\Jailoo-stage5b-patch.zip" $tmp
Copy-Item "$tmp\*" "." -Recurse -Force
dotnet build
dotnet test
```
Миграция **не нужна**: схема БД не меняется.

## Проверка в Swagger
1. Войти как админ `+996700000000`, нажать Authorize.
2. `POST /admin/promo-codes` `{"code":"summer10","discountPercent":10,"maxUses":5}` → `SUMMER10`; повтор → 409 `promo_exists`.
3. `GET /admin/reports/summary` → цифры по вашим тестовым броням.
4. `GET /admin/bookings?q=JL-` → `GET /admin/bookings/{id}` — платежи и журнал.
5. `POST /admin/properties/{id}/moderate` `{"isPublished":false}` — объект пропадает из каталога.
6. `POST /admin/partners` `{"phone":"+996700000555","displayName":"Тест"}` → войти по этому телефону как хозяин.

Выплаты видны, когда есть бронь `completed` в режиме `PAYMENT_MODE=Full`; в режиме депозита выплат нет (остаток хозяин берёт с гостя).

Кыргызские тексты ошибок нужно проверить носителем языка.
