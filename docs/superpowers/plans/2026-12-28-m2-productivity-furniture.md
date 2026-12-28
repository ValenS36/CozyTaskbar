# Cozy Taskbar House (Milestone 2: Furnitur Produktivitas) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Membangun Milestone 2 dari Cozy Taskbar House: tiga jendela produktivitas yang dibuka *on-demand* langsung dari furnitur rumah dan bar HUD, yaitu **Fokus & Task** (`Pomodoro 25/5`, `52/17`, `Deep Work 50/10`, `Flowtime` + daftar *task* manual 0 koin & saldo koin), **Notes** (editor Markdown `.md` lokal dengan pratinjau `FlowDocument`, pencarian/tag, dan sinkronisasi manual), serta **Lemari Buku** (file lokal PDF/EPUB/dokumen atau URL, sampul opsional maks 240 px, pelacak progres, dan buka di aplikasi pembaca bawaan Windows), semuanya 100% offline dan melepas memori saat jendela ditutup.

**Architecture:** Seluruh model data, repository SQLite (memakai tabel `tasks`, `coin_ledger`, `study_sessions`, `notes`, dan `books` yang sudah dibuat pada M1), serta layanan bisnis (`EconomyAndTaskService`, `StudyTimerService`, `NotesService`, `BookshelfService`) berada di `src/CozyHouse.Core` (`net9.0`, tanpa dependensi WPF). Jendela UI ringan (`FocusAndTasksWindow`, `NotesWindow`, `BookshelfWindow`) berada di `src/CozyHouse.App/Productivity/` dengan satu *resource dictionary* bersama (`CozyToolTheme.xaml`), dirender memakai WPF native (`SoftwareOnly`) dan `FlowDocument` tanpa WebView2 atau paket NuGet baru. Setiap pop-up dibuat saat dibuka dan dilepas referensinya saat ditutup agar pemakaian RAM tetap dalam anggaran.

**Tech Stack:** C# / .NET 9 (`net9.0` & `net9.0-windows`), WPF (`SoftwareOnly`, `FlowDocument`), `Microsoft.Data.Sqlite` (`9.0.23`), `SkiaSharp` (`4.159.0`, hanya untuk resize thumbnail sampul buku), `System.Text.Json`, xUnit (`tests/CozyHouse.Core.Tests` & `tests/CozyHouse.App.Tests`). Tidak ada paket NuGet baru.

**Spec:** [docs/superpowers/specs/2026-12-27-cozy-taskbar-house-design.md](../../specs/2026-12-27-cozy-taskbar-house-design.md) *(Milestone 2 dari 5. Milestone M3 untuk AI Companion & Task Generator, M4 untuk Shop/Dekorasi/Custom Karakter/pipeline `pixel-normalize`, dan M5 untuk fitur online akan direncanakan setelah review pengguna pada M2.)*

## Global Constraints

- **Platform & build:** Windows 10/11, `.NET SDK 9.0.301` (`net9.0` / `net9.0-windows`), *framework-dependent build* `win-x64` tanpa hardcode `<RuntimeIdentifier>` di `.csproj`.
- **Tanpa paket baru & tanpa WebView2:** Tidak menambah WebView2, parser PDF/EPUB, atau `System.Windows.Forms`/`System.Drawing`. Pratinjau Markdown memakai WPF `FlowDocument` murni.
- **Anggaran RAM:** *Overlay* diam tetap ringan (M1 *Private Working Set* `24.0 MB`, `Private Commit` `35.6 MB`); saat 1 pop-up terbuka tetap `< 90 MB` *Private Commit* / target spesifikasi `55–90 MB`; jendela pop-up tidak disimpan di memori saat tertutup (`Closed` melepas referensi).
- **Otonomi offline:** Seluruh fitur M2 berjalan 100% offline tanpa memanggil AI atau jaringan.
- **Aturan koin (Keputusan Pengguna & Spec Bagian 8.3–8.4):**
  - *Task* manual (`source = "manual"`) bernilai **0 koin**.
  - Batas koin *task* AI (`source = "ai"`, disiapkan untuk M3): `clamp` `10–100` koin per *task*, batas klaim harian `500` koin/hari.
  - Bonus sesi belajar fokus: `actualFocusMinutes / 5` (pembulatan ke bawah, 0 koin bila `< 5` menit).
- **Preset teknik belajar (Spec Bagian 8.3):** `Pomodoro` (`25/5`), `52/17` (`52/17`), `Deep Work` (`50/10`), dan `Flowtime` (stopwatch naik, durasi istirahat `max(1, actualFocusMinutes / 5)`).
- **Penyimpanan file lokal:**
  - Database: `%AppData%\CozyTaskbarHouse\data\cozyhouse.db` (pakai skema 12 tabel yang sudah ada, tanpa mengubah kolom).
  - Notes: `%AppData%\CozyTaskbarHouse\data\notes\*.md` (UTF-8 polos).
  - Sampul buku: `%AppData%\CozyTaskbarHouse\data\covers\<book-id>.png` (diperkecil proporsional, tinggi maks `240 px`).
- **Tema UI pop-up:** Mengikuti *Master Palette* *warm cozy* (`#2B1B17` latar, `#3B241B` panel/input, `#1E1310` garis tepi, `#F2DEC4` teks krem, `#F2C96B` aksen aktif kuning lampu, `#4E3022` hover).

## Review Focus

Lima kasus tepi yang diturunkan dari spesifikasi dan dikunci dengan pengujian pada task pemiliknya:

1. **Klaim koin ganda atau melebihi batas harian:** Menyelesaikan *task* yang sama dua kali tidak boleh menambah saldo `coin_ledger` dua kali, dan `task` manual harus selalu bernilai `0` koin walau pemanggil mengirim nilai positif *(diuji di Task 1)*.
2. **Timer fokus tetap akurat saat aplikasi disembunyikan di *System Tray* atau PC *sleep/wake*:** `StudyTimerService` wajib menghitung waktu lewat selisih *timestamp* `IClock.Now`, bukan jumlah *tick*; bila sesi `25` menit terlewati saat hidden, `Tick()` langsung menyelesaikannya, mencatat `actual_minutes = 25`, memberi `5` koin, dan melepas mode fokus karakter *(diuji di Task 2)*.
3. **Path traversal & editan eksternal pada *Notes*:** `NotesService` harus memastikan semua file `.md` tetap berada di dalam folder `data/notes/` (menolak `../` pada nama file atau jalur), dan `SyncFromDisk()` harus menambah file `.md` baru, memperbarui waktu ubah, serta membersihkan baris DB yang file fisiknya sudah dihapus *(diuji di Task 3)*.
4. **Skema URL berbahaya & file buku hilang di *Bookshelf*:** `BookshelfService` harus menolak skema selain `http`/`https` untuk item URL (seperti `javascript:` atau `file:`), mendeteksi file lokal yang dipindah/dihapus (`IsTargetMissing`), dan menolak progres di luar `0..total_pages` *(diuji di Task 4)*.
5. **Integrasi pop-up *on-demand* dan pelepasan memori:** Menutup `FocusAndTasksWindow`, `NotesWindow`, atau `BookshelfWindow` harus melepas referensi jendela dan menghentikan timer UI-nya, sementara sesi belajar aktif tetap dilanjutkan di latar belakang lewat `StudyTimerService` *(diuji di Task 8)*.

---

## Struktur File

```text
src/
  CozyHouse.Core/
    Domain/
      ProductivityModels.cs                # Enum & record Tasks, Coins, Study, Notes, Books
    Persistence/
      CoinLedgerRepository.cs              # Saldo koin, insert ledger, total harian AI
      TaskRepository.cs                    # CRUD tasks + transaksi idempoten complete
      StudySessionRepository.cs            # Simpan & riwayat study_sessions + menit hari ini
      NotesRepository.cs                   # Indeks SQLite notes + cari/filter folder/tag
      BooksRepository.cs                   # CRUD SQLite books + filter status/kategori/cari
    Productivity/
      EconomyAndTaskService.cs             # Aturan manual 0 koin, clamp AI 10-100, cap 500/hari
      StudyTimerService.cs                 # 4 teknik belajar, timestamp delta, bonus koin, sync FSM
      NotesService.cs                      # File .md lokal, sanitasi path, SyncFromDisk()
      IExternalLauncher.cs                 # Abstraksi Process.Start(UseShellExecute=true)
      BookshelfService.cs                  # Validasi file/URL, progres baca, buka buku
  CozyHouse.App/
    Productivity/
      CozyToolTheme.xaml                   # ResourceDictionary warm cozy bersama 3 jendela
      CoverImageHelper.cs                  # Resize PNG/JPG/WebP ke tinggi maks 240 px (SkiaSharp)
      MarkdownFlowDocumentBuilder.cs       # Konverter ringan Markdown -> WPF FlowDocument
      FocusAndTasksWindow.xaml(.cs)        # Tab Fokus (timer 4 teknik) & Tab Task + saldo koin
      NotesWindow.xaml(.cs)                # Sidebar cari/tag + editor .md + pratinjau/belah
      BookshelfWindow.xaml(.cs)            # Koleksi buku, sampul, progres, badge file hilang
      ToolWindowManager.cs                 # Pembuatan on-demand & pelepasan referensi saat Closed
    Overlay/
      OverlayWindow.xaml.cs                # (Modify) wire hotspot/tombol M2 & tick timer latar
    App.xaml.cs                            # (Modify) inisialisasi service M2 & cleanup shutdown
  CozyHouse.Core/
    Simulation/HouseStateEngine.cs         # (Modify) hapus teks placeholder "(hadir di M2)"
tests/
  CozyHouse.Core.Tests/
    Productivity/
      EconomyAndTaskServiceTests.cs
      StudyTimerServiceTests.cs
      NotesServiceTests.cs
      BookshelfServiceTests.cs
  CozyHouse.App.Tests/
    Productivity/
      CoverImageHelperTests.cs
      MarkdownFlowDocumentBuilderTests.cs
      ToolWindowManagerTests.cs
```

---

### Task 1: Productivity Domain Models, Coin Ledger, Task Repository & Economy Service

**Files:**
- Create: `src/CozyHouse.Core/Domain/ProductivityModels.cs`
- Create: `src/CozyHouse.Core/Persistence/CoinLedgerRepository.cs`
- Create: `src/CozyHouse.Core/Persistence/TaskRepository.cs`
- Create: `src/CozyHouse.Core/Productivity/EconomyAndTaskService.cs`
- Test: `tests/CozyHouse.Core.Tests/Productivity/EconomyAndTaskServiceTests.cs`

**Interfaces:**
- Consumes: `HouseDatabase`, `IClock`
- Produces:
  - `enum StudyTechnique { Pomodoro, Rule5217, DeepWork, Flowtime }`
  - `enum StudyPhase { Idle, Focus, Paused, Break, Completed }`
  - `enum BookStatus { WantToRead, Reading, Finished }`
  - `enum TaskDifficulty { Easy, Medium, Hard }`
  - `sealed record StudySessionRecord(string Id, StudyTechnique Technique, int PlannedMinutes, int ActualMinutes, int CoinsEarned, DateTimeOffset StartedAt, DateTimeOffset? EndedAt)`
  - `sealed record StudyTimerSnapshot(StudyTechnique Technique, StudyPhase Phase, TimeSpan Elapsed, TimeSpan Remaining, int PlannedFocusMinutes, int PlannedBreakMinutes, bool IsCountUp)`
  - `sealed record TaskItem(string Id, string Title, string Description, string Category, TaskDifficulty Difficulty, int CoinReward, string Status, string Source, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt)`
  - `sealed record CoinLedgerEntry(long Id, int Delta, string Reason, string? RefId, DateTimeOffset CreatedAt)`
  - `sealed record NoteRecord(string Id, string Title, string Folder, IReadOnlyList<string> Tags, string FilePath, DateTimeOffset UpdatedAt)`
  - `sealed record BookRecord(string Id, string Title, string Author, string Category, string TargetPath, bool IsUrl, string? CoverPath, BookStatus Status, int CurrentPage, int TotalPages, DateTimeOffset UpdatedAt)`
  - `class CoinLedgerRepository(HouseDatabase database)`: `int GetBalance()`, `int GetDailyAiCoinsEarned(DateTimeOffset localDay)`, `void AddEntry(int delta, string reason, string? refId, DateTimeOffset createdAt)`, `IReadOnlyList<CoinLedgerEntry> ListRecent(int limit = 20)`
  - `class TaskRepository(HouseDatabase database)`: `IReadOnlyList<TaskItem> ListAll(bool includeCompleted = true)`, `TaskItem? GetById(string id)`, `void Insert(TaskItem task)`, `bool TryMarkCompleted(string id, DateTimeOffset completedAt)` (atomic `UPDATE ... WHERE id = $id AND status != 'completed'`), `bool Delete(string id)`
  - `class EconomyAndTaskService(HouseDatabase database, TaskRepository tasks, CoinLedgerRepository ledger, IClock clock)`:
    - Konstanta: `MinAiCoinReward = 10`, `MaxAiCoinReward = 100`, `DailyAiCoinCap = 500`, `SourceManual = "manual"`, `SourceAi = "ai"`, `StatusPending = "pending"`, `StatusCompleted = "completed"`.
    - `static int ClampAiCoinReward(TaskDifficulty difficulty, int suggestedCoins)` (rentang per kesulitan: `Easy 10..30`, `Medium 25..60`, `Hard 50..100`, tetap dalam `10..100`).
    - `int GetCoinBalance()`
    - `TaskItem CreateManualTask(string title, string description = "", string category = "Umum", TaskDifficulty difficulty = TaskDifficulty.Easy)` (selalu `CoinReward = 0`, `Source = "manual"`).
    - `TaskItem CreateAiTask(string title, string description, string category, TaskDifficulty difficulty, int suggestedCoins)` (memakai `ClampAiCoinReward`, `Source = "ai"`).
    - `int CompleteTask(string taskId)` (transaksi atomik tunggal: ubah status hanya bila belum `completed`, catat ke `coin_ledger` bila `CoinReward > 0`; untuk *task* AI dipotong sisa kuota `DailyAiCoinCap`; mengembalikan jumlah koin aktual yang diklaim).
    - `IReadOnlyList<TaskItem> ListTasks(bool includeCompleted = true)`
    - `bool DeleteTask(string taskId)`

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Productivity/EconomyAndTaskServiceTests.cs`**
  - Uji: `CreateManualTask` selalu menghasilkan `CoinReward == 0` dan `CompleteTask` tidak menambah `coin_ledger`.
  - Uji: `ClampAiCoinReward` memotong nilai di bawah/atas batas (`-5` -> `10`, `999` -> `100`, `Easy 50` -> `30`).
  - Uji: memanggil `CompleteTask` dua kali pada *task* AI yang sama hanya mengkredit koin **satu kali** (mengembalikan `0` pada panggilan kedua).
  - Uji: batas harian `DailyAiCoinCap = 500` memotong klaim *task* AI berikutnya saat kuota hari itu tersisa sebagian atau `0`.
  - Uji: `DeleteTask` menghapus *task* dari `ListTasks()`.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter EconomyAndTaskServiceTests`  
Expected: FAIL karena tipe baru belum ada.

- [ ] **Step 3: Implementasikan `ProductivityModels.cs`, `CoinLedgerRepository.cs`, `TaskRepository.cs`, dan `EconomyAndTaskService.cs`**
  - Gunakan kolom tabel `tasks` dan `coin_ledger` persis sesuai `HouseDatabase.cs` (tanpa mengubah skema).
  - `CompleteTask` menjalankan `UPDATE tasks` dan `INSERT INTO coin_ledger` di dalam satu transaksi SQLite pada `database.OpenConnection()` agar kebal klaim ganda.
  - `GetDailyAiCoinsEarned` memakai batas awal dan akhir hari lokal `localDay` dalam format ISO-8601 UTC atau membandingkan `DateTimeOffset` hasil parsing `created_at` agar zona waktu `+07:00` akurat.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter EconomyAndTaskServiceTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Domain/ProductivityModels.cs src/CozyHouse.Core/Persistence/CoinLedgerRepository.cs src/CozyHouse.Core/Persistence/TaskRepository.cs src/CozyHouse.Core/Productivity/EconomyAndTaskService.cs tests/CozyHouse.Core.Tests/Productivity/EconomyAndTaskServiceTests.cs
git commit -m "feat: add productivity domain models, task repository, and coin ledger service"
```

---

### Task 2: Study Timer Service & Study Session Persistence

**Files:**
- Create: `src/CozyHouse.Core/Persistence/StudySessionRepository.cs`
- Create: `src/CozyHouse.Core/Productivity/StudyTimerService.cs`
- Test: `tests/CozyHouse.Core.Tests/Productivity/StudyTimerServiceTests.cs`

**Interfaces:**
- Consumes: `HouseDatabase`, `IClock`, `CoinLedgerRepository`, `StudyTechnique`, `StudyPhase`, `StudySessionRecord`, `StudyTimerSnapshot`
- Produces:
  - `class StudySessionRepository(HouseDatabase database)`: `void Insert(StudySessionRecord record)`, `IReadOnlyList<StudySessionRecord> ListRecent(int limit = 20)`, `int GetTotalFocusMinutesToday(DateTimeOffset localDay)`
  - `sealed record StudyPreset(StudyTechnique Technique, string DisplayName, int FocusMinutes, int BreakMinutes, bool IsCountUp)`
  - `class StudyTimerService(IClock clock, StudySessionRepository sessionRepository, CoinLedgerRepository coinLedger, Action<bool> setCharacterFocusMode)`:
    - `static IReadOnlyList<StudyPreset> Presets { get; }` (`Pomodoro`: `25/5`, `Rule5217`: `52/17`, `DeepWork`: `50/10`, `Flowtime`: stopwatch naik)
    - `static int CalculateFocusCoins(int actualFocusMinutes)` (`Math.Max(0, actualFocusMinutes) / 5`)
    - `static int CalculateFlowtimeBreakMinutes(int actualFocusMinutes)` (`Math.Max(1, Math.Max(0, actualFocusMinutes) / 5)`)
    - Events: `event EventHandler<StudySessionRecord>? FocusCompleted;`, `event EventHandler? BreakCompleted;`
    - Methods: `void StartFocus(StudyTechnique technique)`, `void Pause()`, `void Resume()`, `void StartBreak(int? overrideMinutes = null)`, `StudySessionRecord? StopAndSaveFocus()`, `StudyTimerSnapshot Tick()`, `StudyTimerSnapshot GetSnapshot()`
    - Invariant: semua durasi dihitung dari `IClock.Now` dikurangi `_segmentStartUtc` ditambah `_accumulatedBeforePause`; saat fokus dimulai panggil `setCharacterFocusMode(true)`, saat selesai/berhenti panggil `setCharacterFocusMode(false)`.

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Productivity/StudyTimerServiceTests.cs`**
  - Uji: `StartFocus(StudyTechnique.Pomodoro)` memanggil callback fokus `true`, lalu memajukan `FakeClock` tepat `25` menit dan memanggil `Tick()` menyelesaikan sesi, menyimpan `study_sessions` (`planned=25, actual=25, coins=5`), menambah `5` koin ke `coin_ledger`, memanggil callback fokus `false`, dan memicu `FocusCompleted`.
  - Uji: `Pause()` lalu memajukan jam `10` menit tidak menambah waktu terakumulasi; `Resume()` melanjutkan dari sisa waktu sebelumnya.
  - Uji: `Flowtime` berjalan naik (`IsCountUp == true`); `StopAndSaveFocus()` pada `33` menit menyimpan `actual=33, coins=6`, dan `PlannedBreakMinutes` menjadi `6` (`max(1, 33/5)`).
  - Uji: `StopAndSaveFocus()` di bawah `5` menit (misalnya `3` menit) memberi `0` koin dan tidak menulis baris `0`-delta ke `coin_ledger`.
  - Uji: `GetTotalFocusMinutesToday` menjumlahkan sesi hari lokal yang sama dan mengabaikan sesi kemarin.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter StudyTimerServiceTests`  
Expected: FAIL karena kelas belum ada.

- [ ] **Step 3: Implementasikan `StudySessionRepository.cs` dan `StudyTimerService.cs`**
  - Jaga agar `actualFocusMinutes` memakai `Math.Clamp` bila jam sistem mundur (selisih negatif dianggap `0`).
  - `Tick()` mengembalikan `StudyTimerSnapshot` terbaru tanpa alokasi event tambahan bila fase tidak berubah.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter StudyTimerServiceTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Persistence/StudySessionRepository.cs src/CozyHouse.Core/Productivity/StudyTimerService.cs tests/CozyHouse.Core.Tests/Productivity/StudyTimerServiceTests.cs
git commit -m "feat: add wall-clock StudyTimerService and session repository"
```

---

### Task 3: Markdown Notes Service & Repository

**Files:**
- Create: `src/CozyHouse.Core/Persistence/NotesRepository.cs`
- Create: `src/CozyHouse.Core/Productivity/NotesService.cs`
- Test: `tests/CozyHouse.Core.Tests/Productivity/NotesServiceTests.cs`

**Interfaces:**
- Consumes: `HouseDatabase`, `IClock`, `NoteRecord`
- Produces:
  - `class NotesRepository(HouseDatabase database)`: `IReadOnlyList<NoteRecord> List(string? query = null, string? folder = null, string? tag = null)`, `NoteRecord? GetById(string id)`, `void Upsert(NoteRecord note)`, `bool Delete(string id)`, `IReadOnlyList<string> ListFolders()`
  - `sealed record NotesSyncResult(int Added, int Updated, int Removed)`
  - `class NotesService(string notesDirectory, NotesRepository repository, IClock clock)`:
    - `public static string GetDefaultNotesDirectory()` (`%AppData%\CozyTaskbarHouse\data\notes`)
    - `public string NotesDirectory { get; }`
    - `NoteRecord CreateNote(string title, string folder, IReadOnlyList<string> tags, string content)`
    - `NoteRecord SaveNote(string id, string title, string folder, IReadOnlyList<string> tags, string content)`
    - `string ReadContent(string id)` (mengembalikan `""` bila file kosong/tidak ditemukan)
    - `bool DeleteNote(string id, bool deleteFile = true)`
    - `NotesSyncResult SyncFromDisk()` (indeks `.md` baru, perbarui `updated_at` bila mtime berubah, hapus baris DB yang file fisiknya sudah tidak ada)
    - `IReadOnlyList<NoteRecord> Search(string? query = null, string? folder = null, string? tag = null)`
    - `IReadOnlyList<string> ListFolders()`

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Productivity/NotesServiceTests.cs`**
  - Uji: `CreateNote` membuat file `.md` UTF-8 di `notesDirectory` dan menyimpan indeks ke SQLite; `ReadContent` membaca isi persis.
  - Uji: judul dengan karakter berbahaya (`../../evil`) tetap menghasilkan file aman di dalam `notesDirectory` (verifikasi `Path.GetFullPath(note.FilePath)` diawali `Path.GetFullPath(notesDirectory)`).
  - Uji: `Search` memfilter berdasarkan kata kunci judul, folder, dan tag (tidak peka huruf besar/kecil).
  - Uji: `SyncFromDisk()` mendeteksi file `.md` eksternal baru (`Added == 1`), file yang diedit di luar (`Updated == 1`), dan file yang dihapus di luar (`Removed == 1`).
  - Uji: `DeleteNote` menghapus indeks DB sekaligus file `.md`.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter NotesServiceTests`  
Expected: FAIL karena kelas belum ada.

- [ ] **Step 3: Implementasikan `NotesRepository.cs` dan `NotesService.cs`**
  - Serialisasi `tags_json` memakai `System.Text.Json.JsonSerializer`.
  - Buat helper sanitasi slug & guard `EnsureInsideNotesDirectory(string fullPath)` yang melempar `InvalidOperationException` bila jalur keluar dari `NotesDirectory`.
  - Gunakan direktori temp terisolasi di semua unit test (tidak menyentuh `%AppData%`).

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter NotesServiceTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Persistence/NotesRepository.cs src/CozyHouse.Core/Productivity/NotesService.cs tests/CozyHouse.Core.Tests/Productivity/NotesServiceTests.cs
git commit -m "feat: add local Markdown NotesService with manual disk sync"
```

---

### Task 4: Bookshelf Service, Repository & Cover Image Resizer

**Files:**
- Create: `src/CozyHouse.Core/Persistence/BooksRepository.cs`
- Create: `src/CozyHouse.Core/Productivity/IExternalLauncher.cs`
- Create: `src/CozyHouse.Core/Productivity/BookshelfService.cs`
- Create: `src/CozyHouse.App/Productivity/CoverImageHelper.cs`
- Test: `tests/CozyHouse.Core.Tests/Productivity/BookshelfServiceTests.cs`
- Test: `tests/CozyHouse.App.Tests/Productivity/CoverImageHelperTests.cs`

**Interfaces:**
- Consumes: `HouseDatabase`, `IClock`, `BookRecord`, `BookStatus`, `SkiaSharp` (di `CoverImageHelper`)
- Produces:
  - `class BooksRepository(HouseDatabase database)`: `IReadOnlyList<BookRecord> List(BookStatus? status = null, string? query = null, string? category = null)`, `BookRecord? GetById(string id)`, `void Upsert(BookRecord book)`, `bool Delete(string id)`
  - `interface IExternalLauncher { bool TryOpen(string target, out string? errorMessage); }` + `ShellExternalLauncher : IExternalLauncher` (memakai `Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })`)
  - `class BookshelfService(BooksRepository repository, IExternalLauncher launcher, IClock clock)`:
    - `public static string GetDefaultCoversDirectory()` (`%AppData%\CozyTaskbarHouse\data\covers`)
    - `BookRecord AddBook(string title, string author, string category, string targetPath, bool isUrl, int totalPages = 0)`
    - `BookRecord UpdateDetailsAndProgress(string id, string title, string author, string category, BookStatus status, int currentPage, int totalPages)` (clamp `0 <= currentPage <= totalPages` bila `totalPages > 0`; otomatis set `BookStatus.Finished` bila `totalPages > 0 && currentPage == totalPages`)
    - `BookRecord RelinkTarget(string id, string newTargetPath, bool isUrl)`
    - `BookRecord SetCoverPath(string id, string? coverPath)`
    - `bool IsTargetMissing(BookRecord book)` (`false` untuk URL valid; `!File.Exists(book.TargetPath)` untuk file lokal)
    - `bool TryOpenBook(string id, out string? errorMessage)` (tolak URL non-`http`/`https` dan file lokal hilang sebelum memanggil `launcher.TryOpen`)
    - `bool DeleteBook(string id)`
    - `IReadOnlyList<BookRecord> ListBooks(BookStatus? status = null, string? query = null, string? category = null)`
  - `static class CoverImageHelper` (di `CozyHouse.App.Productivity`):
    - `public const int MaxCoverHeight = 240;`
    - `public static string ImportAndResizeCover(string sourceImagePath, string coversDirectory, string bookId)` (simpan PNG ke `coversDirectory/<bookId>.png`, tinggi maks `240 px`, rasio aspek terjaga; bila tinggi asli `<= 240`, jangan diperbesar).

- [ ] **Step 1: Tulis failing test di `BookshelfServiceTests.cs` dan `CoverImageHelperTests.cs`**
  - Uji `BookshelfServiceTests`:
    - Tambah buku lokal & URL valid, filter status/pencarian, edit progres (clamp halaman `999` pada `total=100` menjadi `100` dan status menjadi `Finished`).
    - URL berbahaya (`javascript:alert(1)`, `file:///C:/Windows/win.ini`, `cmd.exe`) ditolak oleh `AddBook`/`RelinkTarget`/`TryOpenBook` dan tidak pernah memanggil `launcher`.
    - File lokal yang hilang terdeteksi oleh `IsTargetMissing == true` dan `TryOpenBook` mengembalikan `false` dengan pesan ramah.
    - `RelinkTarget` memperbaiki lokasi file hilang sehingga `TryOpenBook` kembali memanggil `launcher.TryOpen`.
  - Uji `CoverImageHelperTests`:
    - Buat PNG sementara `600 × 900`, jalankan `ImportAndResizeCover`, verifikasi file hasil berukuran `160 × 240` (`Height <= 240` dan rasio `2:3` terjaga).
    - Buat PNG kecil `100 × 150`, verifikasi tidak diperbesar (`Height == 150`).

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test CozyTaskbarHouse.sln --filter "BookshelfServiceTests|CoverImageHelperTests"`  
Expected: FAIL karena kelas belum ada.

- [ ] **Step 3: Implementasikan `BooksRepository.cs`, `IExternalLauncher.cs`, `BookshelfService.cs`, dan `CoverImageHelper.cs`**
  - Validasi URL memakai `Uri.TryCreate(target, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)`.
  - `CoverImageHelper` menggunakan `SKBitmap.Decode`, `SKBitmap.Resize` (`SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)`), dan `SKImage.Encode(SKEncodedImageFormat.Png, 95)` lalu dispose seluruh resource Skia.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test CozyTaskbarHouse.sln --filter "BookshelfServiceTests|CoverImageHelperTests"`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Persistence/BooksRepository.cs src/CozyHouse.Core/Productivity/IExternalLauncher.cs src/CozyHouse.Core/Productivity/BookshelfService.cs src/CozyHouse.App/Productivity/CoverImageHelper.cs tests/CozyHouse.Core.Tests/Productivity/BookshelfServiceTests.cs tests/CozyHouse.App.Tests/Productivity/CoverImageHelperTests.cs
git commit -m "feat: add BookshelfService, URL safety checks, and cover resizer"
```

---

### Task 5: Lightweight Markdown-to-FlowDocument Renderer

**Files:**
- Create: `src/CozyHouse.App/Productivity/MarkdownFlowDocumentBuilder.cs`
- Test: `tests/CozyHouse.App.Tests/Productivity/MarkdownFlowDocumentBuilderTests.cs`

**Interfaces:**
- Consumes: `System.Windows.Documents`, `System.Windows.Media` (tanpa WebView2 atau paket pihak ketiga)
- Produces:
  - `static class MarkdownFlowDocumentBuilder`:
    - `public static FlowDocument Build(string markdown)` (mendukung heading `#`/`##`/`###`, blok kode ```` ``` ````, list tak berurutan `- `/`* `, list bernomor `1. `, blockquote `> `, garis pemisah `---`, serta inline `**tebal**`, `*miring*`, dan `` `kode` ``; memakai palet *warm cozy*: teks `#F2DEC4`, heading/aksen `#F2C96B`, latar kode `#1E1310`).

- [ ] **Step 1: Tulis failing STA test di `tests/CozyHouse.App.Tests/Productivity/MarkdownFlowDocumentBuilderTests.cs`**
  - Uji: input `# Judul`, paragraf dengan `**tebal**`, `*miring*`, dan `` `kode` ``, bullet list `- Satu\n- Dua`, blockquote `> Kutipan`, dan blok kode ```` ```\nint x = 1;\n``` ```` menghasilkan `FlowDocument` dengan blok `Paragraph` dan `List` sesuai urutan serta teks lengkap tanpa crash.
  - Uji: string kosong atau `null` mengembalikan `FlowDocument` kosong yang valid.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj --filter MarkdownFlowDocumentBuilderTests`  
Expected: FAIL karena kelas belum ada.

- [ ] **Step 3: Implementasikan `src/CozyHouse.App/Productivity/MarkdownFlowDocumentBuilder.cs`**
  - Gunakan parser baris sederhana + scanner inline satu lintasan; bekukan (`Freeze()`) semua `SolidColorBrush` statis agar hemat memori.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj --filter MarkdownFlowDocumentBuilderTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.App/Productivity/MarkdownFlowDocumentBuilder.cs tests/CozyHouse.App.Tests/Productivity/MarkdownFlowDocumentBuilderTests.cs
git commit -m "feat: add lightweight warm-cozy Markdown FlowDocument renderer"
```

---

### Task 6: Shared Cozy Tool Theme & `FocusAndTasksWindow`

**Files:**
- Create: `src/CozyHouse.App/Productivity/CozyToolTheme.xaml`
- Create: `src/CozyHouse.App/Productivity/FocusAndTasksWindow.xaml`
- Create: `src/CozyHouse.App/Productivity/FocusAndTasksWindow.xaml.cs`

**Interfaces:**
- Consumes: `StudyTimerService`, `StudySessionRepository`, `EconomyAndTaskService`, `IClock`, `StudyTechnique`, `StudyPhase`, `TaskDifficulty`
- Produces:
  - `CozyToolTheme.xaml`: `ResourceDictionary` bersama berisi palet *warm cozy* (`#2B1B17`, `#3B241B`, `#4E3022`, `#1E1310`, `#F2DEC4`, `#F2C96B`), style tombol utama/sekunder, textbox, tab, listbox, dan checkbox.
  - `class FocusAndTasksWindow : Window`:
    - Constructor: `(StudyTimerService timerService, StudySessionRepository sessionRepository, EconomyAndTaskService economyService, IClock clock)`
    - `public void SelectTab(string tabName)` (`"focus"` atau `"tasks"`)
    - Tab **Fokus**: saldo koin saat ini, total menit fokus hari ini, pilihan 4 preset (`Pomodoro 25/5`, `52/17`, `Deep Work 50/10`, `Flowtime`), tampilan jam besar `MM:SS` (atau `HH:MM:SS` untuk Flowtime > 59 menit), tombol `Mulai` / `Jeda` / `Lanjut` / `Istirahat` / `Berhenti & Simpan`, dan daftar 10 riwayat sesi terakhir.
    - Tab **Task**: form tambah *task* manual (judul, deskripsi singkat, kategori, kesulitan, label jelas `0 koin (manual)`), filter `Aktif` / `Semua`, daftar *task* dengan tombol/checkbox `Selesai` (menampilkan koin yang didapat bila `> 0`) dan tombol `Hapus`.
    - `DispatcherTimer` 1 detik hanya aktif saat jendela terbuka dan berhenti di `OnClosed` (termasuk melepas langganan event `FocusCompleted`/`BreakCompleted`).

- [ ] **Step 1: Buat `CozyToolTheme.xaml` dengan palet *warm cozy* ringkas**
  - Hindari animasi/efek blur `DropShadowEffect` berat agar RAM dan CPU komposisi *software* tetap sangat kecil.

- [ ] **Step 2: Buat `FocusAndTasksWindow.xaml` dan `FocusAndTasksWindow.xaml.cs`**
  - Set `ShowInTaskbar="True"`, `WindowStartupLocation="CenterScreen"`, ukuran awal nyaman `440 × 500`, `MinWidth="380"`, `MinHeight="420"`.
  - Beri `x:Name` yang jelas dan pastikan semua event handler (`FocusCompleted`, `BreakCompleted`, timer `Tick`) di-*unsubscribe* di `OnClosed`.

- [ ] **Step 3: Verifikasi build Debug & Release**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug --nologo; dotnet build CozyTaskbarHouse.sln -c Release --nologo`  
Expected: Build berhasil (0 warnings, 0 errors).

- [ ] **Step 4: Commit**

```bash
git add src/CozyHouse.App/Productivity/CozyToolTheme.xaml src/CozyHouse.App/Productivity/FocusAndTasksWindow.xaml src/CozyHouse.App/Productivity/FocusAndTasksWindow.xaml.cs
git commit -m "feat: add shared cozy tool theme and FocusAndTasksWindow"
```

---

### Task 7: `NotesWindow` & `BookshelfWindow`

**Files:**
- Create: `src/CozyHouse.App/Productivity/NotesWindow.xaml`
- Create: `src/CozyHouse.App/Productivity/NotesWindow.xaml.cs`
- Create: `src/CozyHouse.App/Productivity/BookshelfWindow.xaml`
- Create: `src/CozyHouse.App/Productivity/BookshelfWindow.xaml.cs`

**Interfaces:**
- Consumes: `CozyToolTheme.xaml`, `NotesService`, `MarkdownFlowDocumentBuilder`, `BookshelfService`, `CoverImageHelper`
- Produces:
  - `class NotesWindow : Window`:
    - Constructor: `(NotesService notesService)`
    - Ukuran awal `760 × 500` (`MinWidth="600"`, `MinHeight="400"`).
    - Sidebar kiri: input pencarian, filter folder, tombol `+ Baru`, tombol `Sinkronisasi` (memanggil `SyncFromDisk()` dan menampilkan ringkasan jumlah ditambah/diperbarui/dihapus), daftar catatan.
    - Area kanan: field `Judul`, `Folder`, `Tag (pisah koma)`, tombol mode `Edit` / `Pratinjau` / `Belah`, editor teks polos Markdown (`TextBox` monospace `Consolas`), `FlowDocumentScrollViewer` memakai `MarkdownFlowDocumentBuilder.Build`, tombol `Simpan` dan `Hapus` (dengan konfirmasi `MessageBox`).
  - `class BookshelfWindow : Window`:
    - Constructor: `(BookshelfService bookshelfService, string coversDirectory)`
    - Ukuran awal `740 × 500` (`MinWidth="600"`, `MinHeight="400"`).
    - Toolbar atas: kotak cari, filter status (`Semua`, `Ingin Dibaca`, `Sedang Dibaca`, `Selesai`), tombol `+ Buku File` (`OpenFileDialog` untuk PDF/EPUB/DOCX/TXT/semua file), tombol `+ Tautan URL`.
    - Daftar buku kiri + panel detail/progres kanan: menampilkan thumbnail sampul (`BitmapCacheOption.OnLoad` agar file PNG tidak terkunci di disk saat diganti/dihapus!) atau kartu sampul placeholder *warm cozy*, judul, penulis, kategori, badge status, badge peringatan `File tidak ditemukan` + tombol `Tautkan Ulang`, tombol `Buka`, `Pilih Sampul` (`CoverImageHelper.ImportAndResizeCover`), input `Halaman saat ini` / `Total halaman` + *progress bar*, tombol `Simpan Progres`, dan `Hapus`.

- [ ] **Step 1: Buat `NotesWindow.xaml` dan `NotesWindow.xaml.cs`**
  - Panggil `notesService.SyncFromDisk()` sekali saat jendela dibuka agar file `.md` eksternal langsung terindeks.
  - Gunakan `MarkdownFlowDocumentBuilder.Build(EditorTextBox.Text)` setiap kali berpindah ke mode `Pratinjau`/`Belah` atau saat mengetik dengan jeda sederhana (atau tombol refresh/saat edit) agar tidak membebani CPU.

- [ ] **Step 2: Buat `BookshelfWindow.xaml` dan `BookshelfWindow.xaml.cs`**
  - Pastikan semua pemuatan gambar sampul memakai `BitmapCacheOption.OnLoad` + `Freeze()` dan tangani file sampul hilang/rusak dengan jatuh kembali ke placeholder tanpa crash.
  - Dialog sederhana untuk tambah URL (`title`, `author`, `category`, `url`) dibuat sebagai dialog WPF ringan tanpa WinForms.

- [ ] **Step 3: Verifikasi build Debug & Release**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug --nologo; dotnet build CozyTaskbarHouse.sln -c Release --nologo`  
Expected: Build berhasil (0 warnings, 0 errors).

- [ ] **Step 4: Commit**

```bash
git add src/CozyHouse.App/Productivity/NotesWindow.xaml src/CozyHouse.App/Productivity/NotesWindow.xaml.cs src/CozyHouse.App/Productivity/BookshelfWindow.xaml src/CozyHouse.App/Productivity/BookshelfWindow.xaml.cs
git commit -m "feat: add NotesWindow and BookshelfWindow productivity popups"
```

---

### Task 8: `ToolWindowManager`, Overlay Wiring, Background Focus Tick & Memory Verification

**Files:**
- Create: `src/CozyHouse.App/Productivity/ToolWindowManager.cs`
- Modify: `src/CozyHouse.Core/Simulation/HouseStateEngine.cs` (perbarui teks `PlaceholderMessage` hotspot M2 agar rapi bila ditampilkan di konteks non-overlay)
- Modify: `src/CozyHouse.App/Overlay/OverlayWindow.xaml.cs`
- Modify: `src/CozyHouse.App/App.xaml.cs`
- Test: `tests/CozyHouse.App.Tests/Productivity/ToolWindowManagerTests.cs`

**Interfaces:**
- Consumes: `FocusAndTasksWindow`, `NotesWindow`, `BookshelfWindow`, `StudyTimerService`, `StudySessionRepository`, `EconomyAndTaskService`, `NotesService`, `BookshelfService`, `OverlayWindow`
- Produces:
  - `sealed class ToolWindowManager : IDisposable`:
    - Generic factory-based *on-demand* holder: `ShowOrActivate<TWindow>(string key, Func<TWindow> factory) where TWindow : Window`, `bool IsOpen(string key)`, `int OpenCount`, `void CloseAll()`.
    - Menjamin satu instance aktif per kunci (`"focus"`, `"notes"`, `"bookshelf"`), mengaktifkan jendela yang sudah terbuka, dan menghapus referensi dari dictionary saat `Closed` sehingga GC dapat langsung melepas memori jendela.
  - Integrasi di `App.xaml.cs`:
    - Membangun `CoinLedgerRepository`, `TaskRepository`, `StudySessionRepository`, `NotesRepository`, `BooksRepository`, `EconomyAndTaskService`, `StudyTimerService` (dengan callback `active => overlayWindow.SetCharacterFocusMode(active)`), `NotesService`, `BookshelfService`, dan `ToolWindowManager`.
    - Menambahkan event `OverlayWindow.ToolRequested(object?, string)` untuk membuka:
      - `"bookshelf"` -> `BookshelfWindow`
      - `"study_desk"` / `"note_board"` -> `NotesWindow`
      - `"wall_clock"` / `"focus"` -> `FocusAndTasksWindow` (tab `"focus"`)
    - `StudyTimerService.Tick()` dipanggil secara ringan setiap 1 detik lewat timer latar belakang (tetap jalan saat `OverlayWindow` disembunyikan di *System Tray* agar sesi fokus tidak pernah tertinggal), dan saat `FocusCompleted` terpicu: tampilkan balon bicara `"Sesi fokus selesai! +X koin."` (atau tanpa `+0 koin` bila `< 5` menit) serta putar `SystemSounds.Asterisk.Play()`.
    - `DisposeResources()` memanggil `_toolWindowManager.CloseAll()`, menghentikan timer latar 1 detik, dan melepas langganan event `StudyTimerService` secara aman.
  - Perbarui tooltip/pesan tombol `SettingsButton` di `OverlayWindow.xaml.cs` menjadi `"Pengaturan hadir di M3."` (karena pengaturan API AI & karakter masuk M3).

- [ ] **Step 1: Tulis failing STA test di `tests/CozyHouse.App.Tests/Productivity/ToolWindowManagerTests.cs`**
  - Uji: `ShowOrActivate("notes", ...)` membuat instance 1 kali; panggilan kedua mengembalikan instance yang sama (`factoryCalls == 1`); setelah `window.Close()`, `IsOpen("notes") == false`, `OpenCount == 0`, dan panggilan berikutnya membuat instance baru (`factoryCalls == 2`).
  - Uji: `CloseAll()` menutup seluruh jendela aktif dan mereset `OpenCount` menjadi `0`.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj --filter ToolWindowManagerTests`  
Expected: FAIL karena `ToolWindowManager` belum ada.

- [ ] **Step 3: Implementasikan `ToolWindowManager.cs`, perbarui `HouseStateEngine.cs`, `OverlayWindow.xaml.cs`, dan `App.xaml.cs`**
  - Pastikan `OverlayWindow.SetCharacterFocusMode(bool active)` memanggil `_engine.SetFocusMode(active)`, memperbarui tab ruangan (`UpdateRoomTabsUi()`), dan me-render ulang frame bila tidak sedang hidden.
  - Pastikan di `OverlayWindow.xaml.cs`, klik `bookshelf`, `study_desk`, `note_board`, `wall_clock`, dan `FocusButton` memancarkan event `ToolRequested` alih-alih menampilkan balon placeholder `(hadir di M2)`.

- [ ] **Step 4: Jalankan seluruh build & test suite `Release`**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug --nologo; dotnet test CozyTaskbarHouse.sln -c Release --nologo`  
Expected: 0 warnings, 0 errors, seluruh test `CozyHouse.Core.Tests` dan `CozyHouse.App.Tests` PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.App/Productivity/ToolWindowManager.cs src/CozyHouse.Core/Simulation/HouseStateEngine.cs src/CozyHouse.App/Overlay/OverlayWindow.xaml.cs src/CozyHouse.App/App.xaml.cs tests/CozyHouse.App.Tests/Productivity/ToolWindowManagerTests.cs
git commit -m "feat: wire on-demand M2 productivity windows and background focus timer"
```

- [ ] **Step 6: Verifikasi RAM langsung & daftar uji manual M2**
  - Jalankan `CozyHouse.App.exe` build `Release` dan ukur `Private Working Set` (Task Manager), `PrivateMemorySize64`, dan `Total WorkingSet64` saat *idle* (target tetap ringan mendekati M1 `24.0 MB` *Private Working Set*, `< 90 MB` *Private Commit* saat 1 pop-up terbuka).
  - Siapkan daftar uji manual untuk pengguna: buka **Fokus & Task** dari tombol HUD / jam dinding, jalankan `Pomodoro` singkat (pastikan karakter pindah ke `Kamar` mode `Study`), tambah *task* manual (0 koin), klik **Meja Belajar / Papan Notes** untuk membuat catatan `.md` + pratinjau Markdown + sinkronisasi file luar, klik **Lemari Buku** untuk menambah file PDF lokal/URL + sampul + progres + buka aplikasi pembaca Windows.

---

## Self-Review

1. **Cakupan spesifikasi M2:** Seluruh lingkup M2 Bagian 11 spesifikasi tercakup (`StudyTimerService` + 4 teknik belajar + bonus koin + `FocusAndTasksWindow` dengan tab daftar *task* manual 0 koin, `NotesService` + `.md` lokal + cari/tag + sinkronisasi manual + pratinjau `FlowDocument`, `BookshelfService` + file lokal/URL + sampul manual maks 240 px + progres + buka pembaca Windows, pop-up *on-demand* lepas memori saat ditutup).
2. **Kesesuaian skema M1:** Seluruh repository (`CoinLedgerRepository`, `TaskRepository`, `StudySessionRepository`, `NotesRepository`, `BooksRepository`) memakai tabel dan kolom yang sudah ada di `HouseDatabase.cs` tanpa migrasi skema.
3. **Konsistensi nama & tipe:** `StudyTechnique`, `StudyPhase`, `BookStatus`, `TaskDifficulty`, `EconomyAndTaskService`, `StudyTimerService`, `NotesService`, `BookshelfService`, `CoverImageHelper`, `MarkdownFlowDocumentBuilder`, `FocusAndTasksWindow`, `NotesWindow`, `BookshelfWindow`, dan `ToolWindowManager` konsisten di seluruh blok **Interfaces** dan struktur file.
4. **Review Focus:** Kelima kasus tepi (klaim ganda & cap harian koin, timer *timestamp delta* saat hidden/sleep, path traversal & sinkronisasi disk *Notes*, blokir URL berbahaya & deteksi file buku hilang, pelepasan memori pop-up *on-demand*) semuanya punya test spesifik di Task 1, 2, 3, 4, dan 8.
5. **Proporsi:** Rencana fokus pada kontrak, nilai pasti dari spesifikasi, dan daftar assertion pengujian tanpa menyalin implementasi panjang.
