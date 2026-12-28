# Cozy Taskbar House (Milestone 3: AI Companion & Task Koin) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Membangun Milestone 3 dari Cozy Taskbar House: pendamping AI berbasis Cloud API milik pengguna (mendukung protokol **OpenAI-compatible** dan **Gemini API**), penyimpanan API key terenkripsi Windows DPAPI tanpa paket NuGet baru, riwayat obrolan karakter (`chat_messages`), jendela **Chat AI** (`AiChatWindow`) dengan mode eksplisit **"Buat Task"** dan kartu pratinjau/konfirmasi berbatas koin `10–100` (cap harian `500`), jendela **Pengaturan** (`SettingsWindow`, termasuk *toggle* bisukan suara notifikasi), serta tampilan akurat koin hasil klaim *task* AI di `FocusAndTasksWindow` dari `coin_ledger`.

**Architecture:** Seluruh model AI, kontrak penyimpanan kunci (`ISecretStore`), validasi URL endpoint, repository `chat_messages` dan `AiSettings`, serta adaptor HTTP (`AiClientService`) berada di `src/CozyHouse.Core` (`net9.0`, dapat diuji 100% offline dengan `FakeHttpMessageHandler` dan `FakeSecretStore`). Enkripsi lokal memakai Win32 `crypt32.dll` DPAPI (`CryptProtectData`/`CryptUnprotectData`, lingkup `CurrentUser`) di `src/CozyHouse.App/Ai/DpapiSecretStore.cs` tanpa paket NuGet tambahan. `AiChatWindow` dan `SettingsWindow` dibuka *on-demand* lewat `ToolWindowManager` dan memakai tema bersama `CozyToolTheme.xaml`.

**Tech Stack:** C# / .NET 9 (`net9.0` & `net9.0-windows`), WPF (`SoftwareOnly`), `HttpClient`, `System.Text.Json`, `Microsoft.Data.Sqlite` (`9.0.23`), Win32 `crypt32.dll` DPAPI P/Invoke, xUnit. Tidak ada paket NuGet baru.

**Spec:** [docs/superpowers/specs/2026-12-27-cozy-taskbar-house-design.md](../../specs/2026-12-27-cozy-taskbar-house-design.md) *(Milestone 3 dari 5. Milestone M4 untuk Shop/Dekorasi/Custom Karakter/pipeline `pixel-normalize` dan M5 untuk fitur online direncanakan setelah review pengguna pada M3.)*

## Global Constraints

- **Platform & build:** Windows 10/11, `.NET SDK 9.0.301` (`net9.0` / `net9.0-windows`), *framework-dependent build* `win-x64` tanpa hardcode `<RuntimeIdentifier>` di `.csproj`.
- **Tanpa paket baru & hemat RAM:** Nol paket NuGet baru, nol model AI lokal, nol `WebView2`, nol `System.Windows.Forms`/`System.Drawing`. Satu `HttpClient` dipakai ulang untuk seluruh aplikasi; *overlay* tetap offline dan tidak pernah memanggil AI untuk gerak otonom.
- **Keamanan API key:** API key **tidak pernah** disimpan sebagai teks biasa di SQLite, file JSON, pesan error, atau log. Disimpan terenkripsi Windows DPAPI (`CurrentUser`) di `%AppData%\CozyTaskbarHouse\data\ai_key.bin`. Header Gemini memakai `x-goog-api-key` (bukan query string `?key=`).
- **Validasi endpoint:** Endpoint wajib `https://`, kecuali *loopback* (`localhost`, `127.0.0.1`, `::1`) yang juga boleh memakai `http://`. Skema lain ditolak.
- **Konteks & batas ekonomi (Spec Bagian 8.4):**
  - Riwayat chat yang dikirim ke AI dibatasi maksimal **12 pesan terakhir** + ringkasan konteks (waktu lokal, ruangan aktif, status FSM karakter, *persona*).
  - Mode **"Buat Task"** eksplisit (terpisah dari obrolan biasa) menghasilkan JSON terstruktur (`title`, `description`, `category`, `difficulty`, `suggested_coins`) yang selalu divalidasi dan di-`clamp` lewat `EconomyAndTaskService.ClampAiCoinReward` (`10–100` koin, cap harian `500` koin/hari), lalu tampil di **kartu pratinjau/konfirmasi** sebelum disimpan.
- **Batas *speech bubble*:** Semua balon bicara pendek di atas kepala karakter maksimal `34` karakter.
- **Skema database:** Pakai tabel `settings`, `chat_messages`, `tasks`, dan `coin_ledger` yang sudah ada di `HouseDatabase.cs` tanpa perubahan skema.

## Review Focus

Lima kasus tepi yang dikunci langsung dengan pengujian pada task pemiliknya:

1. **Kebocoran API key pada log/error atau penyimpanan SQLite:** `AiSettingsRepository` hanya menyimpan metadata non-rahasia di `settings`, `DpapiSecretStore` menyimpan byte terenkripsi (bukan teks asli), dan `AiClientService` menyensor API key jika muncul pada isi error HTTP *(diuji di Task 1 & Task 3)*.
2. **Pemotongan konteks 12 pesan terakhir & toleransi JSON AI berformat Markdown:** `AiClientService` hanya mengirim maksimal 12 pesan terakhir pada payload HTTP, mampu mengekstrak JSON yang dibungkus ```` ```json ... ``` ````, menolak JSON tanpa `title`, dan selalu memotong `suggested_coins` ekstrem (`-50` atau `9999`) ke rentang kesulitan `10..100` *(diuji di Task 3)*.
3. **Kegagalan jaringan, offline, HTTP 401/429/5xx, dan pembatalan saat jendela ditutup:** `AiClientService` mengembalikan `AiResult<T>` dengan pesan error Indonesia ramah tanpa melempar exception yang membekukan rumah, dan `AiChatWindow` membatalkan `CancellationTokenSource` saat `OnClosed` *(diuji di Task 3 & Task 5)*.
4. **Akurasi koin terbayar untuk *task* AI yang terkena batas harian `500`:** Setelah `FocusAndTasksWindow` ditutup dan dibuka kembali, badge koin pada *task* AI yang sudah selesai harus membaca nilai aktual dari `coin_ledger` (bukan `task.CoinReward` yang belum dipotong cap harian) *(diuji di Task 1 & diverifikasi di Task 7)*.
5. **Endpoint cleartext HTTP ke host remote:** `AiSettings.IsValidEndpoint` menolak `http://example.com/...` dan menerima `https://...` serta `http://localhost:...` / `http://127.0.0.1:...` *(diuji di Task 1 & Task 6)*.

---

## Struktur File

```text
src/
  CozyHouse.Core/
    Domain/
      AiModels.cs                          # Enum AiProviderKind, record AiSettings, ChatMessage, AiTaskDraft, AiResult<T>, AiHouseContext
    Persistence/
      AiSettingsRepository.cs              # Simpan metadata AI & MuteNotifications di tabel settings
      ChatMessageRepository.cs             # Simpan/ambil/hapus riwayat di tabel chat_messages
      CoinLedgerRepository.cs              # (Modify) tambah GetAwardedCoinsByRefIds() untuk tampilan koin akurat
    Ai/
      ISecretStore.cs                      # Kontrak Load/Save/Delete API key
      AiClientService.cs                   # Adaptor OpenAI-compatible & Gemini + parser task JSON + sanitasi error
  CozyHouse.App/
    Ai/
      DpapiSecretStore.cs                  # Implementasi Win32 crypt32.dll DPAPI (CurrentUser) di ai_key.bin
      AiChatWindow.xaml(.cs)               # UI obrolan, mode 'Buat Task', kartu pratinjau/konfirmasi
    Settings/
      SettingsWindow.xaml(.cs)             # UI skala/reset/mute, koneksi AI + tes koneksi, persona karakter
    Productivity/
      FocusAndTasksWindow.xaml.cs          # (Modify) baca koin terbayar dari coin_ledger alih-alih cache memori
    Overlay/
      OverlayWindow.xaml.cs                # (Modify) hubungkan ChatButton, double-click karakter, SettingsButton
    App.xaml.cs                            # (Modify) inisialisasi HttpClient tunggal, AiClientService, mute audio, wiring M3
tests/
  CozyHouse.Core.Tests/
    Ai/
      AiSettingsAndChatRepositoryTests.cs
      AiClientServiceTests.cs
  CozyHouse.App.Tests/
    Ai/
      DpapiSecretStoreTests.cs
```

---

### Task 1: AI Domain Models, `AiSettingsRepository`, `ChatMessageRepository` & Ledger Lookup

**Files:**
- Create: `src/CozyHouse.Core/Domain/AiModels.cs`
- Create: `src/CozyHouse.Core/Persistence/AiSettingsRepository.cs`
- Create: `src/CozyHouse.Core/Persistence/ChatMessageRepository.cs`
- Create: `src/CozyHouse.Core/Ai/ISecretStore.cs`
- Modify: `src/CozyHouse.Core/Persistence/CoinLedgerRepository.cs`
- Test: `tests/CozyHouse.Core.Tests/Ai/AiSettingsAndChatRepositoryTests.cs`

**Interfaces:**
- Consumes: `HouseDatabase`, `RoomId`, `CharacterFsmState`, `TaskDifficulty`, `EconomyAndTaskService`
- Produces:
  - `enum AiProviderKind { OpenAiCompatible, Gemini }`
  - `sealed record AiSettings(AiProviderKind Provider, string EndpointUrl, string ModelName, string CharacterDisplayName, string SystemPrompt, string Greeting, bool MuteNotifications)`:
    - `public static AiSettings CreateDefault()` (default `OpenAiCompatible`, endpoint `https://api.openai.com/v1/chat/completions`, model `""`, nama `"Penghuni"`, greeting Indonesia hangat, `MuteNotifications = false`).
    - `public static bool IsValidEndpoint(string? url)` (`https://` wajib; `http://` hanya untuk *loopback*).
  - `sealed record ChatMessageRecord(long Id, string CharacterId, string Role, string Content, DateTimeOffset CreatedAt)`
  - `sealed record AiHouseContext(DateTimeOffset LocalNow, RoomId CurrentRoom, CharacterFsmState FsmState, AiSettings Settings)`
  - `sealed record AiTaskDraft(string Title, string Description, string Category, TaskDifficulty Difficulty, int ClampedCoins)`
  - `sealed record AiResult<T>(bool IsSuccess, T? Value, string? ErrorMessage)`
  - `interface ISecretStore { string? Load(); void Save(string secret); void Delete(); bool HasSecret { get; } }`
  - `class AiSettingsRepository(HouseDatabase database)`: `AiSettings Load()`, `void Save(AiSettings settings)` (hanya menyimpan key non-rahasia di `settings`: `ai_provider`, `ai_endpoint_url`, `ai_model_name`, `character_display_name`, `character_system_prompt`, `character_greeting`, `mute_notifications`).
  - `class ChatMessageRepository(HouseDatabase database)`: `long Append(string characterId, string role, string content, DateTimeOffset createdAt)`, `IReadOnlyList<ChatMessageRecord> ListRecent(string characterId, int limit = 50)`, `int DeleteForCharacter(string characterId)`.
  - `CoinLedgerRepository.GetAwardedCoinsMap(string reason)` (`Dictionary<string, int>` menjumlahkan `delta > 0` dikelompokkan per `ref_id` untuk menampilkan koin terbayar akurat di `FocusAndTasksWindow`).

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Ai/AiSettingsAndChatRepositoryTests.cs`**
  - Uji: `AiSettingsRepository` menyimpan dan memuat ulang seluruh 7 field tanpa pernah membuat key API rahasia di tabel `settings`.
  - Uji: `AiSettings.IsValidEndpoint` menerima `https://api.openai.com/v1/chat/completions`, `https://generativelanguage.googleapis.com`, `http://localhost:11434/v1/chat/completions`, `http://127.0.0.1:8080/v1/chat/completions`; menolak `http://example.com/v1/chat/completions`, `javascript:alert(1)`, `file:///tmp`, string kosong.
  - Uji: `ChatMessageRepository.Append` / `ListRecent(charId, 12)` mengembalikan 12 pesan terbaru dalam urutan kronologis naik (siap dikirim ke AI), memisahkan riwayat per `characterId`, dan `DeleteForCharacter` membersihkan hanya karakter terkait.
  - Uji: `CoinLedgerRepository.GetAwardedCoinsMap(CoinLedgerRepository.ReasonAiTask)` mengembalikan jumlah koin aktual per `ref_id` (termasuk saat terpotong cap harian `500`).

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter AiSettingsAndChatRepositoryTests`  
Expected: FAIL karena tipe baru belum ada.

- [ ] **Step 3: Implementasikan `AiModels.cs`, `ISecretStore.cs`, `AiSettingsRepository.cs`, `ChatMessageRepository.cs`, dan tambahkan `GetAwardedCoinsMap` pada `CoinLedgerRepository.cs`**
  - `ListRecent` mengambil `ORDER BY id DESC LIMIT $limit` lalu dibalik ke urutan kronologis naik (`oldest -> newest`).
  - `Save` di `AiSettingsRepository` berjalan di dalam satu transaksi SQLite agar konsisten.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter AiSettingsAndChatRepositoryTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Domain/AiModels.cs src/CozyHouse.Core/Ai/ISecretStore.cs src/CozyHouse.Core/Persistence/AiSettingsRepository.cs src/CozyHouse.Core/Persistence/ChatMessageRepository.cs src/CozyHouse.Core/Persistence/CoinLedgerRepository.cs tests/CozyHouse.Core.Tests/Ai/AiSettingsAndChatRepositoryTests.cs
git commit -m "feat: add AI domain models, settings and chat repositories, and coin map lookup"
```

---

### Task 2: Windows DPAPI Secret Store (Zero Extra NuGet Packages)

**Files:**
- Create: `src/CozyHouse.App/Ai/DpapiSecretStore.cs`
- Test: `tests/CozyHouse.App.Tests/Ai/DpapiSecretStoreTests.cs`

**Interfaces:**
- Consumes: `ISecretStore`
- Produces:
  - `sealed class DpapiSecretStore(string filePath) : ISecretStore`:
    - `public static string GetDefaultSecretPath()` (`%AppData%\CozyTaskbarHouse\data\ai_key.bin`)
    - Memakai Win32 `crypt32.dll` (`CryptProtectData` & `CryptUnprotectData`, flag `CRYPTPROTECT_UI_FORBIDDEN = 0x01`, lingkup `CurrentUser`) serta `kernel32.dll` `LocalFree` di blok `finally` untuk membebaskan buffer native.
    - `Save` menulis secara atomik (file sementara + `File.Move(..., overwrite: true)`).
    - `Load` mengembalikan `null` dengan aman bila file tidak ada, kosong, atau byte korup / tidak bisa didekripsi.
    - `Delete` menghapus file tanpa error bila sudah tidak ada.

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.App.Tests/Ai/DpapiSecretStoreTests.cs`**
  - Uji: `Save("sk-test-secret-12345")` menulis file biner yang **tidak** memuat string teks asli `"sk-test-secret-12345"` (UTF-8), `HasSecret == true`, `Load()` mengembalikan persis `"sk-test-secret-12345"`.
  - Uji: `Load()` pada file korup (`[0x01, 0x02, 0x03]`) mengembalikan `null` tanpa crash.
  - Uji: `Delete()` menghapus file dan membuat `HasSecret == false`, `Load() == null`.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj --filter DpapiSecretStoreTests`  
Expected: FAIL karena `DpapiSecretStore` belum ada.

- [ ] **Step 3: Implementasikan `src/CozyHouse.App/Ai/DpapiSecretStore.cs`**
  - Pastikan semua alokasi `Marshal.AllocHGlobal` / pointer native dari `CryptProtectData` & `CryptUnprotectData` dibebaskan di blok `finally` (`Marshal.ZeroFreeGlobalAllocAnsi`/manual zeroing byte buffer untuk keamanan ekstra).

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj --filter DpapiSecretStoreTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.App/Ai/DpapiSecretStore.cs tests/CozyHouse.App.Tests/Ai/DpapiSecretStoreTests.cs
git commit -m "feat: add zero-dependency Win32 DPAPI secret store for API keys"
```

---

### Task 3: `AiClientService` (OpenAI-Compatible & Gemini Adaptor + Task JSON Parser)

**Files:**
- Create: `src/CozyHouse.Core/Ai/AiClientService.cs`
- Test: `tests/CozyHouse.Core.Tests/Ai/AiClientServiceTests.cs`

**Interfaces:**
- Consumes: `HttpClient`, `ISecretStore`, `AiSettings`, `ChatMessageRecord`, `AiHouseContext`, `AiTaskDraft`, `AiResult<T>`, `EconomyAndTaskService.ClampAiCoinReward`
- Produces:
  - `class AiClientService(HttpClient httpClient, ISecretStore secretStore)`:
    - Konstanta: `MaxContextMessages = 12`.
    - `Task<AiResult<string>> SendChatAsync(AiHouseContext context, IReadOnlyList<ChatMessageRecord> history, string userMessage, CancellationToken ct = default)`
    - `Task<AiResult<AiTaskDraft>> GenerateTaskAsync(AiHouseContext context, string userGoal, CancellationToken ct = default)`
    - `Task<AiResult<string>> TestConnectionAsync(AiSettings settings, CancellationToken ct = default)`
    - `static string BuildOpenAiRequestUrl(string endpointUrl)` (append `/v1/chat/completions` atau `/chat/completions` bila user hanya mengisi base URL).
    - `static string BuildGeminiRequestUrl(string endpointUrl, string modelName)` (arah ke `.../models/{model}:generateContent` tanpa menaruh API key di URL!).
    - `static AiResult<AiTaskDraft> ParseTaskDraft(string rawText)` (buang pagar ```` ```json ```` / ```` ``` ````, ekstrak objek JSON `{...}`, wajibkan `title`, petakan `difficulty`, `clamp` koin lewat `EconomyAndTaskService.ClampAiCoinReward`).
    - Sanitasi error: selalu ganti kemunculan `apiKey` pada pesan error dengan `"[REDACTED]"`.

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Ai/AiClientServiceTests.cs`**
  - Uji: `SendChatAsync` dengan **OpenAI-compatible** mengirim `Authorization: Bearer <key>`, memangkas 20 pesan riwayat menjadi maksimal **12 pesan** terakhir + 1 pesan system + pesan user terbaru, dan memparsing `choices[0].message.content`.
  - Uji: `SendChatAsync` dengan **Gemini** mengirim header `x-goog-api-key` (dan tidak memuat key di URI!), lalu memparsing `candidates[0].content.parts[0].text`.
  - Uji: `GenerateTaskAsync` memparsing JSON yang dibungkus ```` ```json ... ``` ```` dan memotong `suggested_coins = 9999` pada `easy` menjadi `30` (serta `-50` menjadi `10`).
  - Uji: `ParseTaskDraft` menolak JSON tanpa `title` dan teks non-JSON dengan pesan error ramah.
  - Uji: saat API key kosong, endpoint tidak valid (`http://remote.example.com`), HTTP 401/429/500, atau `HttpRequestException` (offline), hasil adalah `IsSuccess == false` dengan pesan error Indonesia dan **tidak pernah** mengandung API key asli.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter AiClientServiceTests`  
Expected: FAIL karena `AiClientService` belum ada.

- [ ] **Step 3: Implementasikan `src/CozyHouse.Core/Ai/AiClientService.cs`**
  - Gunakan `System.Text.Json.JsonDocument` / `JsonSerializer` tanpa pustaka eksternal.
  - Timeout per panggilan HTTP diatur lewat `CancellationTokenSource.CreateLinkedTokenSource(ct)` (misalnya `30 detik`).

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter AiClientServiceTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Ai/AiClientService.cs tests/CozyHouse.Core.Tests/Ai/AiClientServiceTests.cs
git commit -m "feat: add OpenAI-compatible and Gemini AiClientService with task JSON parsing"
```

---

### Task 4: Fix M2 Carry-Over in `FocusAndTasksWindow` (Accurate Coins from `coin_ledger`)

**Files:**
- Modify: `src/CozyHouse.App/Productivity/FocusAndTasksWindow.xaml.cs`

**Interfaces:**
- Consumes: `CoinLedgerRepository.GetAwardedCoinsMap(string reason)`, `EconomyAndTaskService`
- Produces:
  - `FocusAndTasksWindow` membaca jumlah koin terbayar aktual untuk *task* AI yang sudah selesai langsung dari `coin_ledger` (tetap memakai constructor kompatibel atau parameter opsional `CoinLedgerRepository? coinLedgerRepository = null` agar tidak merusak kontrak lama).

- [ ] **Step 1: Perbarui `FocusAndTasksWindow.xaml.cs`**
  - Saat `RefreshTasks()` memuat ulang daftar *task* selesai, baca peta `GetAwardedCoinsMap(CoinLedgerRepository.ReasonAiTask)` dari `CoinLedgerRepository` agar *task* AI yang terpotong cap harian `500` tetap menampilkan nilai koin aktual setelah jendela ditutup & dibuka ulang.

- [ ] **Step 2: Verifikasi build Release**

Run: `dotnet build CozyTaskbarHouse.sln -c Release --nologo`  
Expected: 0 warnings, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/CozyHouse.App/Productivity/FocusAndTasksWindow.xaml.cs
git commit -m "fix: display actual awarded AI task coins from coin_ledger"
```

---

### Task 5: `AiChatWindow` (Obrolan AI, Mode "Buat Task", Kartu Pratinjau)

**Files:**
- Create: `src/CozyHouse.App/Ai/AiChatWindow.xaml`
- Create: `src/CozyHouse.App/Ai/AiChatWindow.xaml.cs`

**Interfaces:**
- Consumes: `CozyToolTheme.xaml`, `AiClientService`, `AiSettingsRepository`, `ChatMessageRepository`, `EconomyAndTaskService`, `IClock`, `Func<AiHouseContext>`
- Produces:
  - `class AiChatWindow : Window`:
    - Constructor: `(AiClientService aiClient, AiSettingsRepository settingsRepo, ChatMessageRepository chatRepo, EconomyAndTaskService economyService, IClock clock, string activeCharacterId, Func<AiHouseContext> contextProvider)`
    - Event: `event EventHandler<string>? CharacterReplied;` (mengirim ringkasan balasan `<= 34` karakter untuk balon bicara *overlay*).
    - Ukuran `460 × 560` (`MinWidth="380"`, `MinHeight="420"`), `ShowInTaskbar="True"`, `WindowStartupLocation="CenterScreen"`.
    - Header: nama karakter + status API (`Siap` / `API key belum diisi`) + saldo koin + tombol `Bersihkan`.
    - Area chat: daftar pesan bergaya gelembung (kiri = karakter warna hangat `#3B241B`, kanan = user warna `#4E3022`), otomatis gulir ke bawah saat pesan baru masuk.
    - **Kartu Pratinjau Task AI** (tersembunyi sampai mode **"Buat Task"** berhasil): menampilkan `Judul`, `Deskripsi`, `Kategori`, `Kesulitan`, *badge* `+X koin`, tombol **Simpan ke Task** (memanggil `economyService.CreateAiTask(...)` + refresh saldo), dan tombol **Batal**.
    - Banner error/offline ramah (tidak pernah menampilkan API key mentah).
    - Bar bawah: tombol toggle/aksi **"Buat Task"**, kotak pesan, tombol **Kirim**.
    - `CancellationTokenSource` aktif dibatalkan di `OnClosed` dan semua event dilepas bersih.

- [ ] **Step 1: Buat `AiChatWindow.xaml` dan `AiChatWindow.xaml.cs`**
  - Merge `CozyToolTheme.xaml`; nol shader/blur berat.
  - Saat mengirim chat: simpan pesan user ke `chat_messages`, panggil `SendChatAsync`, simpan balasan karakter bila sukses, picu `CharacterReplied` (potong aman ke `<= 34` karakter).
  - Saat menekan **"Buat Task"**: panggil `GenerateTaskAsync` dengan isi kotak pesan sebagai tujuan/konteks, tampilkan kartu pratinjau untuk disetujui atau dibatalkan pengguna (tidak menyimpan otomatis sebelum user menekan **Simpan ke Task**).

- [ ] **Step 2: Verifikasi build Debug & Release**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug --nologo; dotnet build CozyTaskbarHouse.sln -c Release --nologo`  
Expected: 0 warnings, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/CozyHouse.App/Ai/AiChatWindow.xaml src/CozyHouse.App/Ai/AiChatWindow.xaml.cs
git commit -m "feat: add AiChatWindow with explicit task generation preview card"
```

---

### Task 6: `SettingsWindow` (Tampilan, Audio, Koneksi Cloud AI, Persona Karakter)

**Files:**
- Create: `src/CozyHouse.App/Settings/SettingsWindow.xaml`
- Create: `src/CozyHouse.App/Settings/SettingsWindow.xaml.cs`

**Interfaces:**
- Consumes: `CozyToolTheme.xaml`, `AiSettingsRepository`, `ISecretStore`, `AiClientService`
- Produces:
  - `class SettingsWindow : Window`:
    - Constructor: `(AiSettingsRepository aiSettingsRepo, ISecretStore secretStore, AiClientService aiClient, int currentScale, Action<int> onScaleSelected, Action onResetPosition)`
    - Event: `event EventHandler<AiSettings>? SettingsSaved;`
    - Ukuran `500 × 580` (`MinWidth="440"`, `MinHeight="480"`), `ShowInTaskbar="True"`, `WindowStartupLocation="CenterScreen"`.
    - Bagian **Tampilan & Audio**: tombol skala `1x` / `2x` / `3x`, tombol `Reset Posisi di Atas Taskbar`, checkbox `Bisukan suara notifikasi belajar`.
    - Bagian **Koneksi Cloud AI**: combo provider (`OpenAI-compatible`, `Gemini`), input `Endpoint URL` (validasi langsung lewat `AiSettings.IsValidEndpoint`), input `Nama Model`, `PasswordBox` `API Key` (tidak pernah mengisi ulang key lama ke teks terbuka; tampilkan status `"Tersimpan (terenkripsi DPAPI)"` / `"Belum diisi"`), tombol `Simpan Key`, `Hapus Key`, dan `Tes Koneksi` (memakai `AiClientService.TestConnectionAsync`).
    - Bagian **Kepribadian Karakter**: `Nama Karakter`, `Sapaan`, `System Prompt` (multi-baris).
    - Bagian **Lokasi Data**: tampilkan `%AppData%\CozyTaskbarHouse\data` (read-only).
    - Tombol **Simpan Pengaturan** dan **Tutup**; batalkan `CancellationTokenSource` tes koneksi di `OnClosed`.

- [ ] **Step 1: Buat `SettingsWindow.xaml` dan `SettingsWindow.xaml.cs`**
  - Validasi endpoint sebelum menyimpan (`https://` atau `http://` loopback saja) dengan pesan error inline ramah.

- [ ] **Step 2: Verifikasi build Debug & Release**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug --nologo; dotnet build CozyTaskbarHouse.sln -c Release --nologo`  
Expected: 0 warnings, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/CozyHouse.App/Settings/SettingsWindow.xaml src/CozyHouse.App/Settings/SettingsWindow.xaml.cs
git commit -m "feat: add SettingsWindow for AI connection, persona, scale, and audio mute"
```

---

### Task 7: Wire M3 into `OverlayWindow` & `App.xaml.cs` + Live Verification

**Files:**
- Modify: `src/CozyHouse.App/Overlay/OverlayWindow.xaml.cs`
- Modify: `src/CozyHouse.App/App.xaml.cs`

**Interfaces:**
- Consumes: `AiSettingsRepository`, `ChatMessageRepository`, `DpapiSecretStore`, `AiClientService`, `AiChatWindow`, `SettingsWindow`, `ToolWindowManager`, `CoinLedgerRepository`
- Produces:
  - Klik **tombol Chat** (atau **klik ganda karakter**) memancarkan `ToolRequested("chat")` -> membuka `AiChatWindow` lewat `ToolWindowManager`.
  - Klik **tombol Pengaturan** memancarkan `ToolRequested("settings")` -> membuka `SettingsWindow` lewat `ToolWindowManager`.
  - `App.xaml.cs` menyimpan satu `HttpClient` yang di-dispose di `DisposeResources()`, membaca `MuteNotifications` sebelum memutar `SystemSounds.Asterisk.Play()`, meneruskan `CoinLedgerRepository` ke `FocusAndTasksWindow`, serta memicu `HandleCharacterClicked()` + balon bicara pendek (`<= 34` char) saat `AiChatWindow.CharacterReplied` terpicu.
  - Perbarui tooltip `SettingsButton` menjadi `"Pengaturan"` (opsional bersih).

- [ ] **Step 1: Perbarui `OverlayWindow.xaml.cs` dan `App.xaml.cs`**
  - Pastikan semua jendela baru (`"chat"`, `"settings"`) ditutup dengan aman di `DisposeResources()` melalui `ToolWindowManager`, dan `HttpClient.Dispose()` dipanggil setelah `ToolWindowManager.Dispose()`.
  - Tambahkan fungsi kecil `TruncateForBubble(string text)` (maks `34` karakter) untuk `CharacterReplied`.

- [ ] **Step 2: Jalankan full build & test suite `Release`**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug --nologo; dotnet test CozyTaskbarHouse.sln -c Release --nologo`  
Expected: 0 warnings, 0 errors, seluruh test `CozyHouse.Core.Tests` dan `CozyHouse.App.Tests` PASS.

- [ ] **Step 3: Commit**

```bash
git add src/CozyHouse.App/Overlay/OverlayWindow.xaml.cs src/CozyHouse.App/App.xaml.cs src/CozyHouse.App/Overlay/OverlayWindow.xaml
git commit -m "feat: wire AiChatWindow, SettingsWindow, and mute setting into app"
```

- [ ] **Step 4: Verifikasi RAM langsung & daftar uji manual M3**
  - Jalankan `CozyHouse.App.exe` build `Release` dan ukur `Private Working Set`, `PrivateMemorySize64`, dan `Total WorkingSet64` saat *idle* (target tetap dekat baseline `24 MB` *Private Working Set*).
  - Siapkan daftar uji manual untuk pengguna: buka **Pengaturan**, masukkan API key + endpoint + model milik sendiri, tekan **Tes Koneksi**, buka **Chat AI**, kirim obrolan santai, coba tombol **"Buat Task"**, tinjau kartu pratinjau + hadiah koin (`10–100`), simpan ke **Task**, selesaikan di **Fokus & Task**, dan uji mode bisukan suara notifikasi.

---

## Self-Review

1. **Cakupan spesifikasi M3:** Seluruh lingkup M3 Bagian 11 spesifikasi tercakup (enkripsi DPAPI API key, `AiClientService` OpenAI-compatible & Gemini, `AiChatWindow`, *persona* karakter, generator *task* JSON + validasi batas koin `10–100` & cap `500/hari`, gelembung dialog karakter, plus `SettingsWindow` dan *toggle* suara notifikasi dari M2).
2. **Keamanan:** Nol penyimpanan API key teks biasa, header `x-goog-api-key` untuk Gemini, validasi endpoint `https://` / loopback, penyensoran key di pesan error, dan zeroing buffer native DPAPI.
3. **Carry-over M2:** `_awardedCoinsByTaskId` di `FocusAndTasksWindow` diganti pembacaan langsung dari `coin_ledger` (`GetAwardedCoinsMap`), dan `MuteNotifications` dihubungkan ke suara notifikasi selesai belajar.
4. **Konsistensi nama & tipe:** `AiProviderKind`, `AiSettings`, `ChatMessageRecord`, `AiHouseContext`, `AiTaskDraft`, `AiResult<T>`, `ISecretStore`, `DpapiSecretStore`, `AiSettingsRepository`, `ChatMessageRepository`, `AiClientService`, `AiChatWindow`, dan `SettingsWindow` konsisten di seluruh task.
5. **Proporsi:** Rencana ringkas, fokus pada kontrak, signature, dan pengujian spesifik tanpa menyalin isi penuh kelas implementasi.
