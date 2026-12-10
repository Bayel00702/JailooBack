# Этап 5E: фото через Cloudinary

Миграция **не нужна**: таблица `photos` уже есть. Cloud name (`dcvi1kp3v`) прописан в `appsettings.json`, он не секретный.

## 1. Ключи (один раз, в своём терминале, не в чат)
В Cloudinary: Dashboard, Settings, API Keys (Programmable Media). Скопируйте API Key и API Secret и выполните в PowerShell из папки проекта:
```powershell
dotnet user-secrets set "Cloudinary:ApiKey" "ВАШ_API_KEY" --project src/Jailoo.Api
dotnet user-secrets set "Cloudinary:ApiSecret" "ВАШ_API_SECRET" --project src/Jailoo.Api
```
Секрет нигде не светите: не присылайте его в чат, не кладите в `appsettings.json` и git. На сервере это переменные окружения `Cloudinary__ApiKey` и `Cloudinary__ApiSecret`. Если секрет уже попал куда-то лишний, сделайте в Cloudinary Regenerate.

## 2. Как это работает
1. `POST /partner/photos/sign` `{"ownerType":"property","ownerId":"..."}` возвращает `uploadUrl` и `fields` (подпись, папка, разрешённые форматы).
2. Браузер отправляет `multipart/form-data` на `uploadUrl`: все поля `fields` как есть плюс файл в поле `file`. Cloudinary в ответе вернёт `public_id`.
3. `POST /partner/photos` `{"ownerType":"property","ownerId":"...","publicId":"..."}`: сервер **сам проверяет** файл через API Cloudinary (формат jpg/png/webp, до 10 МБ, размеры) и сохраняет запись. Клиентским ссылкам и размерам не доверяем. Если файл не подошёл, он удаляется из облака.
4. Первое фото владельца становится обложкой автоматически.

Файл можно загрузить только в папку своего владельца (`jailoo/{тип}/{id}`): подпись выдаётся под эту папку, а `publicId` проверяется на принадлежность ей.

Пример кода для фронта:
```js
const sig = await api.post('/partner/photos/sign', { ownerType: 'property', ownerId });
const form = new FormData();
Object.entries(sig.fields).forEach(([k, v]) => form.append(k, v));
form.append('file', file);
const up = await fetch(sig.uploadUrl, { method: 'POST', body: form }).then(r => r.json());
await api.post('/partner/photos', { ownerType: 'property', ownerId, publicId: up.public_id });
```

## 3. Эндпоинты
Хозяин (`/api/v1/partner/photos`, свои объекты и юниты) и админ (`/api/v1/admin/photos`, любые, плюс `ownerType=location`):

| Метод и путь | Назначение |
|---|---|
| POST `/sign` | подпись для загрузки |
| POST `/` | сохранить загруженное фото |
| GET `/?ownerType=&ownerId=` | список фото владельца (с id) |
| POST `/{id}/cover` | сделать обложкой |
| POST `/reorder` | `{"ownerType","ownerId","photoIds":[...]}`: новый порядок |
| DELETE `/{id}` | удалить (из БД и из Cloudinary); если была обложка, новой станет первая |

До 20 фото на один объект. Фото показываются в каталоге как раньше (`photos` и `cover` в карточках).

Ошибки: `cloudinary_not_configured` (503, нет ключей), `cloudinary_unavailable` (503), `photo_owner_invalid`, `photo_public_id_invalid`, `photo_asset_not_found`, `photo_format_invalid`, `photo_too_large`, `photo_limit`, `photo_exists`, `photo_order_invalid`.

## Установка
```powershell
$tmp = Join-Path $env:TEMP "jailoo5e"
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive "$HOME\Downloads\Jailoo-stage5e-patch.zip" $tmp
Copy-Item "$tmp\*" "." -Recurse -Force
dotnet build
dotnet test
dotnet run --project src/Jailoo.Api
```

## Проверка в Swagger
Загрузить файл в Cloudinary через Swagger нельзя (нужен multipart на другой адрес), поэтому шаг 2 проще сделать в Postman или в консоли браузера. Проверить без загрузки можно так: `POST /partner/photos/sign` с вашим `ownerId` вернёт поля и ссылку; без ключей в секретах вернётся 503 `cloudinary_not_configured`.
