# Этап 5D: отзывы и скидка −5% за отзыв

Миграция **не нужна**: таблицы `reviews` и `promo_codes` уже есть.

## Как это работает
- Отзыв можно оставить только по **завершённой** брони (`completed`), один отзыв на бронь.
- Отзыв попадает на модерацию (`pending`). В каталоге (`GET /properties/{id}`) и в списке отзывов виден только после того, как админ поставил `approved`.
- За отзыв гость сразу получает **личный промокод −5%** (`THX-XXXXXXXX`): один раз, 180 дней, только для него.
- Личные промокоды теперь работают и в `/cart/quote`, если гость вошёл (раньше расчёт был анонимным, и такой промокод давал `promo_invalid`).
- Публично показывается только имя автора, без фамилии.

## Эндпоинты
| Метод и путь | Доступ | Назначение |
|---|---|---|
| POST `/bookings/{id}/review` | турист | `{"rating":5,"text":"..."}`; ответ 201 с промокодом |
| GET `/bookings/{id}/review` | турист | мой отзыв (404, если не оставлен) |
| GET `/me/promo-codes` | турист | мои действующие промокоды |
| GET `/properties/{id}/reviews?page=&pageSize=` | все | одобренные отзывы объекта |
| GET `/admin/reviews?status=&propertyId=` | admin | список для модерации |
| POST `/admin/reviews/{id}/status` | admin | `{"status":"approved"}` или `"hidden"` |

Коды ошибок: `review_rating_invalid`, `review_text_invalid`, `review_not_allowed` (бронь не завершена), `review_exists`, `review_status_invalid`.

## Установка (PowerShell, из папки проекта)
```powershell
$tmp = Join-Path $env:TEMP "jailoo5d"
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive "$HOME\Downloads\Jailoo-stage5d-patch.zip" $tmp
Copy-Item "$tmp\*" "." -Recurse -Force
dotnet build
dotnet test
dotnet run --project src/Jailoo.Api
```

## Проверка в Swagger
Бронь становится `completed` сама через 15 минут после даты выезда, а даты в будущем. Для проверки переведите тестовую бронь вручную в Neon (SQL Editor), подставив код вашей брони:
```sql
UPDATE bookings SET status = 'completed' WHERE code = 'JL-27-0810-WCED';
```
Дальше:
1. Войти туристом, Authorize.
2. `POST /bookings/{id}/review` `{"rating":5,"text":"Отличное место"}` → 201 и `promoCode`. Повтор → 409 `review_exists`.
3. `GET /me/promo-codes` показывает код. `POST /cart/quote` с `"promoCode":"THX-..."` и тем же токеном снижает цену на 5%.
4. Войти админом: `GET /admin/reviews?status=pending` → `POST /admin/reviews/{id}/status` `{"status":"approved"}`.
5. `GET /properties/{id}/reviews` и `GET /properties/{id}` теперь показывают отзыв и средний рейтинг.
