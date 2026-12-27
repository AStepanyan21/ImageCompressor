# AGENTS.md

Guidance for coding agents working in this repository.

## Project Overview

ImageCompressor is an ASP.NET Core Web API solution for user authentication, two separate image operations: compression (same format, smaller file) and conversion (another format), and video compression. Processing runs in the background (RabbitMQ + MassTransit) and the browser is notified via SignalR.

The solution is split into several projects:

- `ImageCompressor/` - main ASP.NET Core API host: controllers (HTTP only), upload/history/file logic (`Services/ImageService`, `VideoService`), exception middleware (`Middleware/`), startup parts (`Extensions/`), SignalR hub (`Hubs/ProcessingHub`), status-event consumers (`Consumers/`), configuration, Docker files.
- `ImageCompressor.Authorization/` - JWT cookie authentication, user sessions (`UserSessionService`, on top of `ICacheService`), auth services.
- `ImageCompressor.Caching/` - Redis connection (`AddRedisCache`) and the generic `ICacheService`. Does not know what is stored; the code that owns the data owns its keys.
- `ImageCompressor.Core/` - image compression/conversion service on Magick.NET (Apache 2.0) for every format; video compression with FFmpeg (`Video/`).
- `ImageCompressor.Messaging/` - MassTransit over RabbitMQ (`AddMessaging`), message contracts (`ProcessImage`, `ImageStatusChanged`), queue names.
- `ImageCompressor.Processing/` - image processing pipeline consumers (`StartImageProcessingConsumer`, `ProcessImageConsumer`, `FinishImageProcessingConsumer`, `ProcessImageFaultConsumer`), hosted by the API or the worker.
- `ImageCompressor.Worker/` - thin standalone host for the image processing consumers.
- `ImageCompressor.Storage/` - S3-compatible storage integration, intended for MinIO/AWS S3; object keys (`StorageKeys`).
- `ImageCompressor.EntityFramework/` - EF Core PostgreSQL context, entities, repositories, migrations.
- `ImageCompressor.Models/` - request/response DTOs.
- `ImageCompressor.Exceptions/` - shared exception type (`ApiException`). Used by every layer, so it must not depend on ASP.NET Core.
- `ImageCompressor.Tests/` - xUnit unit tests and integration tests (`Integration/`, real API + Testcontainers).
- `ClientApp/` - React + Vite SPA (login, registration, `/compress`, `/convert` and `/video` pages, each with its own history). Built into `ImageCompressor/wwwroot`.

The public API surface is currently small:

- `POST /api/auth/register` - `{ username, password, confirmPassword }`, signs the user in.
- `POST /api/auth/login` - `{ username, password }`.
- `POST /api/auth/logout` - clears the session and cookie (works without a valid session).
- `GET /api/auth/me` - current user `{ username }` or 401.
- `POST /api/image/compress` - multipart `file` (up to 4 GB) + optional `quality` (1-100, default 75). Keeps the source format (HEIC/HEIF becomes JPEG). Stores the original, queues processing, returns **202** with the record in `Pending` state (also while RabbitMQ is down: the command waits in the outbox). 400 bad image/>100 MP, 413 too large. Authenticated.
- `POST /api/image/convert` - multipart `file` + required `format` (`jpeg|png|webp|avif|gif|bmp|tiff`) + optional `quality` (only for lossy JPEG/WebP/AVIF, default 90; ignored otherwise, the conversion is lossless). 400 also for a missing/unknown format or when the image is already in that format. Same 202/413 as compress.
- `GET /api/image[?operation=compress|convert]` - current user's history (any status), newest first; all operations without the filter. Authenticated.
- `GET /api/image/{id}` - one image record. Authenticated, owner only.
- `GET /api/image/{id}/content[?download=true]` - streams the result (compressed or converted) from S3 (409 until completed). Authenticated, owner only.
- `GET /api/image/{id}/original[?download=true]` - streams the original (404 for old records without one). Authenticated, owner only.
- `DELETE /api/image/{id}` - deletes the record and both S3 objects, 204. Authenticated, owner only.
- `POST /api/video/compress` - multipart `file` (MP4/MOV/MKV/WebM, up to 4 GB) + optional `preset` (`high|balanced|small`, default `balanced`) + optional `maxResolution` (`720|1080`). Same 202/413 as images, 400 when the signature is not a supported video or for bad options. Authenticated.
- `GET /api/video`, `GET /api/video/{id}`, `GET /api/video/{id}/content[?download=true]`, `GET /api/video/{id}/original[?download=true]`, `DELETE /api/video/{id}` - like the image endpoints; content and original support range requests, delete also stops processing.
- SignalR hub `/hubs/images` (authenticated by the same cookie) - server sends `imageUpdated` with the full image record on every status change and `videoUpdated` with the full video record on every status or progress change.

All error responses use the `{ "message": "..." }` shape (including model validation errors).
Auth endpoints never return the JWT in the body; it is only set as an HttpOnly cookie.

## Runtime And Tooling

- Target framework: `net9.0`.
- SDK selection is controlled by `global.json`, currently requesting .NET SDK `9.0.0` with roll-forward enabled.
- Packages follow the target framework: Microsoft.* / EF Core 9.0.x, Npgsql EF 9.0.x (`Microsoft.EntityFrameworkCore.Relational` is pinned in `ImageCompressor.EntityFramework` because Npgsql depends on an older 9.0.x). Do not move Microsoft.* packages to 10.x/11.x while targeting `net9.0`.
- `AWSSDK.S3` stays on 4.0.x: 4.1.x pulls `System.IO.Hashing` 11, which does not support `net9.0`. MassTransit stays on 8.x (v9 requires a commercial license). Swashbuckle stays on 9.x (10.x moves to Microsoft.OpenApi 2).
- Main local HTTP profile: `http://localhost:5114`.
- Swagger is enabled only in Development.

Useful commands:

```sh
dotnet restore ImageCompressor.sln
dotnet build ImageCompressor.sln
dotnet run --project ImageCompressor/ImageCompressor.csproj
```

Infrastructure services are defined in `ImageCompressor/docker-compose.yml`:

```sh
docker compose -f ImageCompressor/docker-compose.yml up -d
```

The compose file defines PostgreSQL, Redis, MinIO and RabbitMQ (user `RABBITMQ_USER` / `RABBITMQ_PASSWORD`, default `image_compressor` / `image_compressor_password`, management UI on `http://localhost:15672`). MinIO root credentials come from `MINIO_ROOT_USER` / `MINIO_ROOT_PASSWORD` (default `minioadmin`), matching development app settings.

The whole app in Docker (`ImageCompressor/Dockerfile` builds the targets `api` with the SPA built by a Node stage, `worker` and `migrator`, an EF Core migrations bundle; `ImageCompressor/docker-compose.app.yml` adds `migrator` and `minio-init`, which run once, then `api` on port 8080 with `Worker__Enabled=false` and `worker`). `AUTH_SIGNING_KEY` must be set in `ImageCompressor/.env` (see `.env.example`):

```sh
docker compose -f ImageCompressor/docker-compose.yml -f ImageCompressor/docker-compose.app.yml up -d --build
```

Keep the `COPY` list of project files in the Dockerfile in sync when adding a project, and keep app settings in `docker-compose.app.yml` in sync with new configuration sections. `docker-compose.yml` alone must keep working without `.env` (dev.sh uses it).

After the containers are up, initialize MinIO (idempotent, safe to re-run; starts MinIO if it is not running):

```sh
ImageCompressor/scripts/minio-init.sh
```

It waits for MinIO, creates the bucket (`MINIO_BUCKET`, default `mybucket`, must match `AwsOptions:BucketName`) and keeps it private. The bucket must not be public: images are served through the API with per-user access checks.

Apply database migrations:

```sh
dotnet ef database update --project ImageCompressor.EntityFramework --startup-project ImageCompressor
```

Frontend (from `ClientApp/`):

```sh
npm install
npm run dev     # http://localhost:5173, proxies /api and /hubs (WebSocket) to http://localhost:5114
npm test        # vitest
npm run lint    # oxlint
npm run build   # outputs to ImageCompressor/wwwroot
```

The SPA always calls the API with relative `/api/...` URLs (same origin), so the `SameSite=Strict` HttpOnly cookie works without CORS. Do not point it at an absolute API URL. Uploads (`ImageService.compress`/`convert`, `VideoService.compress`) use `XMLHttpRequest` because `fetch` cannot report upload progress; everything else uses `fetch`.

## Configuration

Development configuration lives in `ImageCompressor/appsettings.Development.json`.

Important sections:

- `ConnectionStrings:ImageCompressorDb` - PostgreSQL connection.
- `Redis` - Redis endpoint and password.
- `AuthOptions` - JWT lifetime, signing key, cookie behavior.
- `AwsOptions` - S3/MinIO credentials, bucket, region, and service URL.
- `RabbitMq` - RabbitMQ host, port, vhost, credentials.
- `Worker` - `Enabled` (API hosts the processing consumers, default `true`), `ConcurrentMessageLimit` (images, default 2), `VideoConcurrentMessageLimit` (default 1), `VideoProgressInterval` (default 2 s), `TempDirectory`.
- `Ffmpeg` - `FfmpegPath`, `FfprobePath`, `EncoderSpeed`, `Threads`, `Timeout`.

`ImageCompressor.Worker/appsettings*.json` repeats `ConnectionStrings`, `AwsOptions`, `RabbitMq`, `Worker` and `Ffmpeg`. When the standalone worker runs, set `Worker:Enabled=false` for the API (both may run together; they compete for jobs).

Do not commit real production secrets. If adding new configuration, prefer typed options classes with a `SectionName`; the `AddXxx(configuration)` method of the project that owns them binds them, not `Program.cs`.

## Architecture Notes

### Authentication

Authentication uses JWT bearer auth, but tokens are read from a cookie named by `AuthOptions.CookieKeyName`.

Flow:

1. `AuthService` validates or creates a user.
2. A random `SessionId` is stored in Redis via `UserSessionService`.
3. `JwtTokenService` creates a JWT containing the `SessionId` claim.
4. Controllers write the JWT to a cookie.
5. `UserSessionMiddleware` reads the Redis session and adds user claims to the current identity.

Notes:

- `AuthOptions.Lifetime` is in minutes for the JWT, cookie and Redis session.
- Cookie options are built in one place in `AuthController`; `HttpOnly`/`Secure` default to `true`, development sets `Secure: false` because it runs over http.
- Login returns the same 401 "Invalid username or password" for unknown users and wrong passwords.
- Duplicate username returns 409.
- Passwords are hashed by `PasswordHashService` (ASP.NET Core Identity `PasswordHasher`, PBKDF2-HMAC-SHA512, 210 000 iterations, random salt stored inside the hash).
- Legacy unsalted SHA256 hashes (base64 of a 32-byte digest) are still accepted on login and immediately replaced with a new hash (`IUserRepository.UpdatePasswordHash`); a failed upgrade does not block the login.
- Unknown usernames still run a hash verification so login timing does not reveal whether a user exists.

### Image Compression And Conversion

`IImageCompressionService` has `IdentifyAsync` (header only: format, dimensions, limits) and `CompressAsync(input, output, CompressionOptions)`. Both streams must be seekable; the worker uses temp files because uploads can be 4 GB.

Current behavior:

- Quality is `1..100`, default `75` (`CompressionQuality`). Optional `OutputFormat` target: Jpeg, Png, Webp, Gif, Bmp, Tiff, Avif (`OutputFormats.TryParse` accepts `jpg`/`tif` too).
- Everything is decoded and encoded by Magick.NET. `ImageFormatDetector` recognizes the input by its signature (JPEG, PNG, GIF, WebP, TIFF, BMP, and ISO-BMFF `ftyp` brands for HEIC/HEIF/AVIF) and the format is always passed to ImageMagick explicitly. Anything else is rejected with 400 before ImageMagick sees it: never let ImageMagick auto-detect (it would parse SVG/MVG/PostScript etc.).
- Do not add SixLabors ImageSharp back: version 4 needs a paid license for Release builds.
- HEIC without a target becomes JPEG (HEIC cannot be written).
- JPEG/WebP/AVIF use quality directly (WebP 100 = lossless); PNG below 100 and GIF are quantized to a palette (16-256 colors), PNG always uses zlib level 9; TIFF uses Deflate (Zip); BMP has no options.
- Converting to JPEG/BMP flattens transparency onto white; GIF/WebP targets keep all animation frames (coalesced, GIF re-optimized), other targets decode and keep only the first frame.
- EXIF orientation is applied to pixels, then EXIF/IPTC/XMP are stripped (ICC profile is kept).
- When the format is kept, the result is never larger than the original (original bytes are returned). Conversions always produce the target format.
- Compression passes no target format. Conversion passes the target and its quality (`CompressionQuality.ConversionDefault` = 90 for lossy formats, `OutputFormats.IsLossy`); lossless targets are stored with `Quality = null` and encoded at quality 100, which means no palette reduction and lossless WebP.
- Limits (`ImageLimits`): 4 GiB file size, 100 megapixels. Invalid/unsupported/empty/too-large images throw `ApiException` with 400.

### Video Compression

`IVideoCompressionService` (`ImageCompressor.Core/Video/`, registered by `AddVideoCompressionService`) runs `ffprobe`/`ffmpeg` as separate processes on files.

- Input: MP4, MOV, MKV, WebM, recognized by signature (`VideoFormatDetector`). Always pass the demuxer (`-f`) and `-protocol_whitelist file`: with auto-detection a playlist could make FFmpeg read other files or URLs.
- Output: MP4, H.264 (libx264) + AAC stereo, 8-bit 4:2:0, `+faststart`. Presets `HighQuality`/`Balanced`/`SmallFile` = CRF 20/24/28; optional 1080p/720p limit of the shorter side, never upscaled.
- Metadata (location, etc.) is stripped and the rotation is applied to pixels. If the resolution is kept and the result is not smaller, the original bytes in the original container are returned (with their metadata).
- Limits (`VideoLimits`): 4 GiB, 60 minutes, 4K. The duration is also checked while encoding, because the header may lack it.
- `ApiException` = bad input or timeout, do not retry; other exceptions = problems of the machine (no FFmpeg, no disk space, killed), may be retried. Cancellation kills FFmpeg.
- Pipeline: the same three steps as images with their own queues (`process-video`, `run-video-processing`, `finish-video-processing`) and consumers, so videos never hold up images. The API checks only the signature and never runs FFmpeg for uploads; limits are checked in `ProcessVideoConsumer`.
- `ProcessVideoConsumer` saves the progress every `Worker:VideoProgressInterval` (`IProcessedVideoRepository.UpdateProgress`) and publishes `VideoStatusChanged`. When the update finds no row in `Processing` (deleted), it stops FFmpeg. On shutdown it stops FFmpeg and leaves the message unacknowledged, so RabbitMQ delivers it again.
- A message stays unacknowledged for the whole processing, so RabbitMQ `consumer_timeout` must exceed `Ffmpeg:Timeout` (12 h in `docker-compose.yml`, default 30 min).
- `FfmpegOptions` (section `Ffmpeg`): paths, x264 speed, threads, timeout.
- HDR is not tone-mapped: colors keep their HDR tags in 8 bits.

### Background Processing

Flow: `ImageController.Compress`/`Convert` → `ImageService` → `IdentifyAsync` (convert: reject the same format) → original streamed to S3 → `IProcessedImageRepository.CreateProcessedImage(data, enqueue)`: in one transaction the `Pending` record is inserted and `ProcessImage` is **sent** to queue `process-image` through the bus outbox (an `OutboxMessage` row) → 202. The outbox delivery service sends it to RabbitMQ after the commit. Sending, not publishing, so the queue exists even before any worker started.

Pipeline (`QueueNames`), three steps so that no database transaction stays open during the heavy work:

1. `process-image` → `StartImageProcessingConsumer` (consumer outbox): `TryStartProcessing` (Pending/Processing → Processing; false for finished/deleted) → publishes `ImageStatusChanged` (carries only the id; the API reads the current state from the database) → sends `RunImageProcessing` to `run-image-processing`.
2. `run-image-processing` → `ProcessImageConsumer` (no outbox, no status writes, `Worker:ConcurrentMessageLimit`): skips images that are not `Processing` (deleted/finished) → downloads the original to a temp file → compresses/converts to another temp file → uploads `compressed/{userId}/{guid}{ext}` or `converted/{userId}/{guid}{ext}` → sends `ImageProcessed` to `finish-image-processing`. `ApiException` (bad input) and a missing original send `ImageProcessingFailed` instead, no retry. Other exceptions are retried (5 s, 30 s, 2 min); if the report cannot be sent, the uploaded result is deleted before the retry.
3. `finish-image-processing` → `FinishImageProcessingConsumer` (consumer outbox): `MarkCompleted` → publishes `Completed`, or `MarkFailed` → publishes `Failed`. If `MarkCompleted` returns false (deleted meanwhile, or a duplicate result of a redelivered step 2) the result in the message is deleted from S3.

`ProcessImageFaultConsumer` (consumer outbox) handles `Fault<>` of every step after its retries: `MarkFailed` + `Failed`.

Transactional outbox (`MassTransit.EntityFrameworkCore` 8.x, tables `OutboxMessage`, `OutboxState`, `InboxState`, registered by `AddTransactionalOutbox` in both hosts):

- Bus outbox (API): outside consumers, the scoped `ISendEndpointProvider`/`IPublishEndpoint` write to the scope's `ApplicationContext`; call `SaveChanges` (in the same transaction as the data) for the message to exist.
- Consumer outbox (status steps, `OutboxConsumerDefinition`): `UseEntityFrameworkOutbox` wraps the consumer in a transaction of its scoped `ApplicationContext`; repository `ExecuteUpdate` calls run in it, and `Publish`/`Send` are delivered only after the commit. The inbox skips duplicates. Keep these consumers short. Inside a consumer every new DI scope still resolves to the consume context, so the bus outbox cannot be used there: a status change belongs in an outbox step, never in `ProcessImageConsumer`.

The API consumes `ImageStatusChanged` on a temporary per-instance queue (`ImageStatusChangedConsumer`) and sends the full DTO to `Clients.User(userId)` on `ProcessingHub`. User id = `ClaimTypes.NameIdentifier` added by `UserSessionMiddleware`. The SPA fallback route excludes `/hubs`.


### Storage

`S3StorageService` uploads and downloads objects.

Current behavior:

- `UploadAsync` takes a `Stream` and uses `TransferUtility` (multipart for large files); `DeleteAsync` ignores missing objects.
- Both the original (`originals/{userId}/{guid}{ext}`) and the result (`compressed/...` or `converted/{userId}/{guid}{ext}`) are stored. Keys are generated on the server, only by `StorageKeys`. Never use `IFormFile.FileName` as a key.
- Images uploaded before originals were kept have `OriginalStorageKey = null`; they stay in history without an original.
- The original file name is stored in the database only for display and download naming.
- Videos: `videos/originals/{userId}/{guid}{ext}` and `videos/compressed/...`. `OpenSeekableAsync` returns a seekable stream that requests the object from the current position (`S3SeekableStream`), used for HTTP ranges.
- Files are streamed to clients through `GET /api/image/{id}/content`, not via public S3 URLs.

### Database

EF Core models:

- `User`
  - `UserId`
  - `Username`
  - `HashedPassword`
  - `ProcessedImages`
- `ProcessedImage` (table `ProcessedImages`, formerly `CompressedImages`; one row = one operation, "before" and "after")
  - `ProcessedImageId`
  - `Operation` (`Compress|Convert`, stored as string; old rows with a `TargetFormat` migrated as `Convert`)
  - `ResultStorageKey` (null until completed), `OriginalStorageKey` (null for old records)
  - `OriginalFileName`, `OriginalContentType`, `ResultContentType`
  - `OriginalSize`, `ResultSize`, `Quality` (null for lossless conversions), `TargetFormat` (conversion only)
  - `Status` (`Pending|Processing|Completed|Failed`, stored as string; old rows migrated as `Completed`), `ErrorMessage`
  - `CreatedAt`, `ProcessedAt` (UTC)
  - `UserId`
  - `User`

- `ProcessedVideo` (table `ProcessedVideos`): keys, file name, content types and sizes like `ProcessedImage`; `Preset`, `MaxResolution`, `Status`, `Progress` (percent, null while waiting for its turn), `ErrorMessage`; `DurationSeconds`, `Original/ResultWidth/Height` (after processing); `CreatedAt`, `ProcessedAt`, `UserId`

`Username` has a unique index. `ProcessedImageRepository.GetProcessedImage(id, userId)` / `DeleteProcessedImage(id, userId)` return 404 for images of other users. Status transitions use `ExecuteUpdate` with a status condition, so concurrent deletes and redeliveries are safe.

## Current Repository State To Respect

Check `git status` before starting. Treat uncommitted changes you did not make as user changes and do not revert unrelated edits.

## Coding Guidelines

- Follow the existing project split. Keep API host concerns in `ImageCompressor/`, auth in `ImageCompressor.Authorization/`, storage in `ImageCompressor.Storage/`, Redis in `ImageCompressor.Caching/`, EF concerns in `ImageCompressor.EntityFramework/`, and compression logic in `ImageCompressor.Core/`.
- Prefer dependency injection through service extension methods, matching the current pattern.
- Keep public interfaces small and place implementations as `internal` where possible.
- Use cancellation tokens for database, cache, and external I/O paths.
- Prefer typed request/response DTOs over anonymous response shapes when an endpoint grows beyond trivial use.
- Use `ApiException` for expected API errors if you want the existing exception middleware to format the response.
- Do not add broad refactors while fixing a focused bug.

## Testing And Verification

For code changes, at minimum run:

```sh
dotnet build ImageCompressor.sln
dotnet test ImageCompressor.sln
```

For frontend changes run `npm test`, `npm run lint` and `npm run build` in `ClientApp/`.

Integration tests (`ImageCompressor.Tests/Integration/`, `[Trait("Category", "Integration")]`) need a running Docker daemon: `IntegrationTestFixture` starts PostgreSQL, Redis, MinIO (same image as compose) and RabbitMQ with Testcontainers once per run, applies the migrations, creates the bucket and runs the real API through `WebApplicationFactory<Program>` (environment `IntegrationTests`, settings passed with `UseSetting`, the API hosts the processing consumer). Tests isolate themselves by registering a new user (`fixture.CreateUserAsync()`), never by cleaning the database. Without Docker: `dotnet test ImageCompressor.sln --filter "Category!=Integration"`. New endpoints get integration tests there.

Video tests marked `[FfmpegFact]` run the real FFmpeg (`brew install ffmpeg`); they are skipped when it is not in PATH, except in CI.

CI: `.github/workflows/ci.yml` runs on every pull request into `main` (and on pushes to `main`). The `Backend` job restores, builds (Release) and runs `dotnet test`; the `Frontend` job runs `npm ci`, `npm run lint`, `npm test` and `npm run build` with Node 22. The `Docker` job builds the `api`, `worker` and `migrator` images (not pushed). All checks must be green before merging (make them required in the branch protection rule for `main`). Keep these commands in sync with the workflow when changing them.

For endpoint-level changes, also verify manually through Swagger or HTTP requests after starting dependencies and the API.

One command for the whole local stack (containers, MinIO bucket, migrations, build, API, Vite). Ctrl+C stops the apps, and `stop` stops the containers:

```sh
ImageCompressor/scripts/dev.sh [--worker] [--skip-migrations] [--no-client]
ImageCompressor/scripts/dev.sh stop
```

App output goes to `.dev-logs/` (gitignored). Manual equivalent:

```sh
docker compose -f ImageCompressor/docker-compose.yml up -d
ImageCompressor/scripts/minio-init.sh
dotnet ef database update --project ImageCompressor.EntityFramework --startup-project ImageCompressor
dotnet run --project ImageCompressor/ImageCompressor.csproj   # also runs the processing consumer
(cd ClientApp && npm run dev)
# optional separate worker (then run the API with Worker__Enabled=false):
dotnet run --project ImageCompressor.Worker/ImageCompressor.Worker.csproj
```

Then open `http://localhost:5173` (UI) or `http://localhost:5114/swagger` (API).
