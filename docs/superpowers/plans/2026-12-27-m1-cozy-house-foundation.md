# Cozy Taskbar House (Milestone 1: Fondasi Rumah & Karakter Hidup) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Membangun Milestone 1 dari Cozy Taskbar House: aplikasi desktop pendamping ringan berbasis `.NET 9` untuk Windows berupa jendela *overlay* tanpa bingkai, transparan, tembus klik (*click-through*), dan dapat digeser bebas (`340 × 110 px` kanvas *warm cozy pixel art* dengan skala *integer* `1x`/`2x`/`3x`), ikon *System Tray*, 4 ruangan (`Dapur`, `Ruang Utama`, `Kamar`, `Taman`), karakter placeholder orisinal dengan `ProceduralAnimator` dan `CharacterBehaviorFsm` otonom lokal, *hit-test* furnitur, serta penyimpanan SQLite (`<= 65 MB` RAM saat diam).

**Architecture:** Logika simulasi, domain, dan persistensi SQLite dipisahkan di `src/CozyHouse.Core` (`net9.0`, tanpa ketergantungan WPF) agar mudah diuji unit secara cepat dan dipakai ulang oleh milestone berikutnya. Lapisan tampilan Windows berada di `src/CozyHouse.App` (`net9.0-windows`, WPF + `SkiaSharp`) yang menggambar ke satu `SKBitmap` software berukuran tetap `340 × 110` lalu menyalinnya ke `WriteableBitmap` dengan `BitmapScalingMode.NearestNeighbor` serta `HitTestCore` berbasis *alpha* untuk *click-through* presisi. Kontrak online Fase 2 disiapkan lewat `ISocialSyncService` dan implementasi lokal `OfflineSocialSyncService`.

**Tech Stack:** C# / .NET 9 (`net9.0` & `net9.0-windows`), WPF, `SkiaSharp`, `Microsoft.Data.Sqlite`, `System.Windows.Forms.NotifyIcon` (melalui `<UseWindowsForms>true</UseWindowsForms>` tanpa dependensi tambahan untuk *System Tray*), xUnit (`tests/CozyHouse.Core.Tests` & `tests/CozyHouse.App.Tests`).

**Spec:** [docs/superpowers/specs/2026-12-27-cozy-taskbar-house-design.md](../../specs/2026-12-27-cozy-taskbar-house-design.md) *(Catatan ruang lingkup: rencana ini khusus untuk Milestone 1 dari 5. Milestone M2 sampai M5 masing-masing dibuatkan rencana terpisah setelah hasil review pengguna pada milestone sebelumnya.)*

## Global Constraints

- **Platform & build:** Windows 10/11, `.NET SDK 9.0.301` (`net9.0` / `net9.0-windows`), *framework-dependent build* `win-x64` untuk Fase 1.
- **Anggaran RAM:** Target diam (*idle*) `35–65 MB` (gerbang lulus M1 `<= 65 MB`, anti-tujuan `> 120 MB`); mode tersembunyi di *System Tray* `< 40 MB` dengan *render loop* dijeda penuh.
- **Frame rate adaptif:** `60 FPS` saat aktif, `15–20 FPS` saat diam (*idle*), `0 FPS` (dijeda) saat disembunyikan ke *System Tray*.
- **Kanvas virtual pixel art:** `340 × 110 px`, skala bilangan bulat *nearest-neighbor* saja (`1x` = `340 × 110 px`, bawaan `2x` = `680 × 220 px`, `3x` = `1020 × 330 px`).
- **Master Palette:** *Warm cozy pixel art* (32–48 warna hangat), garis tepi konsisten 1 px cokelat tua `#1E1310` pada furnitur depan dan karakter chibi.
- **Otonomi offline:** Nol panggilan token AI untuk gerak jalan, pindah ruangan, atau aksi harian; 100% berjalan offline.
- **Lokasi database:** `%AppData%\CozyTaskbarHouse\data\cozyhouse.db` dengan seluruh 12 tabel dari spesifikasi dibuat saat inisialisasi.
- **Aset:** Tidak menyertakan aset berhak cipta pihak ketiga; M1 memakai karakter dan furnitur placeholder orisinal.
- **Transparansi WPF:** Dilarang memakai `SKGLControl` atau `WindowsFormsHost` di dalam *overlay* transparan WPF karena merusak *click-through* pada `AllowsTransparency="True"`.

## Review Focus

Lima kasus tepi yang diturunkan dari spesifikasi dan dikunci langsung dengan pengujian pada task pemiliknya:

1. **Koordinat tersimpan berada di luar layar** (misalnya setelah monitor kedua dicabut atau resolusi mengecil): `ScreenBoundsClamp.ClampToWorkArea` harus menarik posisi jendela kembali ke dalam *work area* monitor utama di atas taskbar *(diuji di Task 2)*.
2. **Nilai SQLite korup atau di luar rentang** (`scale` selain `{1, 2, 3}`, `room_id` tidak dikenal, `pos_x` di luar batas lantai): repository harus melakukan fallback aman ke `scale = 2`, `RoomId.Bedroom`, dan `pos_x` terpotong batas lantai tanpa crash saat startup *(diuji di Task 3)*.
3. **Lonjakan *delta time* besar** (misalnya `dt = 300.0f` detik setelah PC *sleep/wake*): `CharacterBehaviorFsm` dan `ProceduralAnimator` harus membatasi `dt` agar karakter tidak melompat keluar ruangan dan pose animasi tidak pernah menghasilkan `NaN` atau `Infinity` *(diuji di Task 4 & Task 5)*.
4. **Konversi klik di berbagai skala integer** (`1x`, `2x`, `3x`): `HouseStateEngine.HitTest` harus memetakan koordinat layar ke ruang virtual `340 × 110` secara identik pada ketiga skala, serta mengembalikan `HitTargetKind.None` untuk area kosong/langit *(diuji di Task 6)*.
5. **Mode fokus dimulai saat karakter berada di ruangan lain** (misalnya `Cook` di `Kitchen`): `SetFocusMode(true)` harus langsung memindahkan karakter ke `RoomId.Bedroom` dalam status `Study`, lalu `SetFocusMode(false)` harus mengembalikan karakter ke jadwal otonom tanpa terkunci selamanya di `Study` *(diuji di Task 4)*.

---

## Struktur File

```text
CozyTaskbarHouse.sln
.gitignore
src/
  CozyHouse.Core/
    CozyHouse.Core.csproj               # Class library net9.0 (Microsoft.Data.Sqlite)
    Domain/
      RoomId.cs                         # Enum 4 ruangan + konversi string DB stabil
      CharacterFsmState.cs              # Enum state aktivitas karakter
      HouseModels.cs                    # Record domain, Pose, Partikel, HitTestResult
      ScreenBoundsClamp.cs              # Geometri 340x110, skala integer, clamp monitor
      Social/
        ISocialSyncService.cs           # Kontrak Fase 2 + RoomSnapshot + Offline stub
    Persistence/
      HouseDatabase.cs                  # Inisialisasi SQLite (12 tabel) + seed awal
      SettingsRepository.cs             # Load/Save pengaturan overlay + fallback aman
      CharacterStateRepository.cs       # Load/Save status karakter + fallback aman
    Simulation/
      IClock.cs                         # Abstraksi waktu lokal (uji deterministik)
      IRandomSource.cs                  # Abstraksi acak (uji deterministik)
      CharacterBehaviorFsm.cs           # FSM otonom, jadwal waktu, mode fokus
      ProceduralAnimator.cs             # Napas, walk tilt, squash/stretch, partikel
      HouseStateEngine.cs               # Koordinasi 4 ruangan, hotspot, tick, FPS adaptif
  CozyHouse.App/
    CozyHouse.App.csproj                # WPF win-x64 net9.0-windows (SkiaSharp, WinForms Tray)
    App.xaml
    App.xaml.cs                         # Komposisi startup, DB init, Tray, save saat keluar
    Rendering/
      MasterPalette.cs                  # 36 warna warm cozy pixel art (#1E1310 outline)
      PlaceholderPixelAssets.cs         # Gambar prosedural pixel-art ruangan & karakter
      HouseSceneRenderer.cs             # Render ke SKBitmap 340x110 (alpha=0 di margin atas)
      PixelCanvasControl.cs             # WriteableBitmap NearestNeighbor + HitTestCore alpha
    Overlay/
      OverlayWindow.xaml                # Jendela transparan tanpa bingkai + HUD bawah
      OverlayWindow.xaml.cs             # DragMove, adaptive timer, speech bubble, klik
      TrayIconController.cs             # NotifyIcon System Tray (Tampil/Skala/Reset/Keluar)
tests/
  CozyHouse.Core.Tests/
    CozyHouse.Core.Tests.csproj         # xUnit net9.0
    Domain/
      DomainModelsTests.cs
      ScreenBoundsClampTests.cs
    Persistence/
      HouseDatabaseTests.cs
      RepositoriesTests.cs
    Simulation/
      CharacterBehaviorFsmTests.cs
      ProceduralAnimatorTests.cs
      HouseStateEngineTests.cs
  CozyHouse.App.Tests/
    CozyHouse.App.Tests.csproj          # xUnit net9.0-windows (uji render buffer & alpha)
    Rendering/
      HouseSceneRendererTests.cs
```

---

### Task 1: Solution Scaffold, Git Init, Core Domain Models & Phase 2 Social Contract

**Files:**
- Create: `.gitignore`
- Create: `CozyTaskbarHouse.sln`
- Create: `src/CozyHouse.Core/CozyHouse.Core.csproj`
- Create: `src/CozyHouse.Core/Domain/RoomId.cs`
- Create: `src/CozyHouse.Core/Domain/CharacterFsmState.cs`
- Create: `src/CozyHouse.Core/Domain/HouseModels.cs`
- Create: `src/CozyHouse.Core/Domain/Social/ISocialSyncService.cs`
- Create: `src/CozyHouse.App/CozyHouse.App.csproj`
- Create: `tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj`
- Create: `tests/CozyHouse.Core.Tests/Domain/DomainModelsTests.cs`

**Interfaces:**
- Consumes: *(tidak ada, task fondasi)*
- Produces:
  - `enum RoomId { Kitchen, Living, Bedroom, Garden }` + `RoomIdExtensions.ToDbKey(this RoomId)` (`"kitchen"`, `"living"`, `"bedroom"`, `"garden"`), `RoomIdExtensions.FromDbKey(string?)` (fallback `RoomId.Bedroom`), `RoomIdExtensions.ToDisplayName(this RoomId)` (`"Dapur"`, `"Ruang Utama"`, `"Kamar"`, `"Taman"`).
  - `enum CharacterFsmState { Idle, Walk, Cook, Eat, Study, Sleep, TendGarden, Talk }`
  - `enum HitTargetKind { None, Character, Furniture }`
  - `enum ParticleKind { Zzz, Steam, Heart, Sparkle }`
  - `record VirtualRect(int X, int Y, int Width, int Height)` dengan `bool Contains(double vx, double vy)`
  - `record FurnitureHotspot(string Id, string Label, RoomId Room, VirtualRect Bounds, string PlaceholderMessage)`
  - `record RoomDefinition(RoomId Id, string DisplayName, int FloorLeftX, int FloorRightX, int FloorY, IReadOnlyList<FurnitureHotspot> Hotspots)`
  - `record CharacterState(string ActiveCharacterId, RoomId CurrentRoomId, CharacterFsmState FsmState, float PosX, DateTimeOffset UpdatedAt)`
  - `record OverlaySettings(double WindowX, double WindowY, bool HasSavedPosition, int Scale, RoomId StartRoom, string ActiveCharacterId)`
  - `record ParticleSnapshot(ParticleKind Kind, float OffsetX, float OffsetY, float LifeRatio)`
  - `record ProceduralPose(float OffsetY, float TiltDegrees, float ScaleX, float ScaleY, bool FacingRight, IReadOnlyList<ParticleSnapshot> Particles)`
  - `record HitTestResult(HitTargetKind Kind, string? TargetId, string? Label, string? PlaceholderMessage)`
  - `record RoomSnapshot(string OwnerName, string CharacterId, RoomId RoomId, IReadOnlyList<string> PlacedItemIds)`
  - `interface ISocialSyncService { Task<RoomSnapshot?> FetchFriendRoomAsync(string friendCode, CancellationToken ct = default); Task<bool> SendVisitAsync(string friendCode, string characterId, CancellationToken ct = default); }`
  - `class OfflineSocialSyncService : ISocialSyncService` (mengembalikan `null` dan `false` tanpa jaringan).

- [ ] **Step 1: Buat `.gitignore`, solution `.NET 9`, dan ketiga file `.csproj`**
  - Inisialisasi `git init` di root repositori (bila belum ada `.git`).
  - `.gitignore` mengabaikan `bin/`, `obj/`, `.vs/`, `*.user`, `data/cozyhouse.db`, dan `*.log`.
  - `CozyHouse.Core.csproj`: `net9.0`, `Nullable=enable`, `ImplicitUsings=enable`, paket `Microsoft.Data.Sqlite`.
  - `CozyHouse.App.csproj`: `net9.0-windows`, `OutputType=WinExe`, `UseWPF=true`, `UseWindowsForms=true`, `RuntimeIdentifier=win-x64`, `Nullable=enable`, referensi `CozyHouse.Core`, paket `SkiaSharp` (pastikan versi stabil terbaru untuk .NET 9).
  - `CozyHouse.Core.Tests.csproj`: `net9.0`, `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`, referensi `CozyHouse.Core`.
  - Daftarkan semua proyek ke `CozyTaskbarHouse.sln` menggunakan `dotnet sln add`.

- [ ] **Step 2: Tulis failing test di `tests/CozyHouse.Core.Tests/Domain/DomainModelsTests.cs`**

```csharp
using CozyHouse.Core.Domain;
using CozyHouse.Core.Domain.Social;
using Xunit;

namespace CozyHouse.Core.Tests.Domain;

public class DomainModelsTests
{
    [Theory]
    [InlineData(RoomId.Kitchen, "kitchen", "Dapur")]
    [InlineData(RoomId.Living, "living", "Ruang Utama")]
    [InlineData(RoomId.Bedroom, "bedroom", "Kamar")]
    [InlineData(RoomId.Garden, "garden", "Taman")]
    public void RoomId_RoundTripsDbKeyAndDisplayName(RoomId room, string key, string label)
    {
        Assert.Equal(key, room.ToDbKey());
        Assert.Equal(room, RoomIdExtensions.FromDbKey(key));
        Assert.Equal(label, room.ToDisplayName());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("attic")]
    public void FromDbKey_UnknownValue_FallsBackToBedroom(string? raw)
    {
        Assert.Equal(RoomId.Bedroom, RoomIdExtensions.FromDbKey(raw));
    }

    [Fact]
    public async Task OfflineSocialSyncService_ReturnsOfflineDefaults()
    {
        ISocialSyncService service = new OfflineSocialSyncService();
        Assert.Null(await service.FetchFriendRoomAsync("FRIEND-123"));
        Assert.False(await service.SendVisitAsync("FRIEND-123", "starter"));
    }
}
```

- [ ] **Step 3: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter DomainModelsTests`  
Expected: FAIL karena tipe `RoomId`, `RoomIdExtensions`, dan `ISocialSyncService` belum ada.

- [ ] **Step 4: Implementasikan `RoomId.cs`, `CharacterFsmState.cs`, `HouseModels.cs`, dan `ISocialSyncService.cs`**
  - Ikuti signature persis di bagian **Interfaces**.
  - `VirtualRect.Contains(vx, vy)` memakai batas setengah terbuka (`vx >= X && vx < X + Width && vy >= Y && vy < Y + Height`).

- [ ] **Step 5: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter DomainModelsTests`  
Expected: PASS (semua kasus lulus).

- [ ] **Step 6: Commit**

```bash
git add .gitignore docs CozyTaskbarHouse.sln src/CozyHouse.Core src/CozyHouse.App/CozyHouse.App.csproj tests/CozyHouse.Core.Tests
git commit -m "chore: scaffold solution, domain models, and offline social contract"
```

---

### Task 2: Virtual Canvas Geometry & Multi-Monitor Screen Bounds Clamp

**Files:**
- Create: `src/CozyHouse.Core/Domain/ScreenBoundsClamp.cs`
- Test: `tests/CozyHouse.Core.Tests/Domain/ScreenBoundsClampTests.cs`

**Interfaces:**
- Consumes: *(tidak ada)*
- Produces:
  - `public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)`
  - `public readonly record struct ScreenPoint(double X, double Y)`
  - `public static class ScreenBoundsClamp`:
    - `public const int VirtualWidth = 340;`
    - `public const int VirtualHeight = 110;`
    - `public const int DefaultScale = 2;`
    - `public static int NormalizeScale(int scale)` (hanya `1`, `2`, `3`; selain itu kembali ke `2`)
    - `public static (double Width, double Height) GetWindowSize(int scale)` (`scale * VirtualWidth`, `scale * VirtualHeight`)
    - `public static ScreenPoint GetDefaultAboveTaskbarPosition(ScreenRect workArea, int scale, double extraHeight = 0)` (rata tengah horizontal, bagian bawah menempel tepat di `workArea.Top + workArea.Height`)
    - `public static ScreenPoint ClampToWorkArea(ScreenPoint position, ScreenRect workArea, int scale, double extraHeight = 0)` (menjamin seluruh jendela termasuk bar HUD berada di dalam `workArea`)
    - `public static ScreenPoint ScreenToVirtual(double screenX, double screenY, int scale)` (dibagi `NormalizeScale(scale)`)

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Domain/ScreenBoundsClampTests.cs`**

```csharp
using CozyHouse.Core.Domain;
using Xunit;

namespace CozyHouse.Core.Tests.Domain;

public class ScreenBoundsClampTests
{
    [Theory]
    [InlineData(1, 340, 110)]
    [InlineData(2, 680, 220)]
    [InlineData(3, 1020, 330)]
    [InlineData(0, 680, 220)]
    [InlineData(4, 680, 220)]
    [InlineData(-2, 680, 220)]
    public void GetWindowSize_EnforcesIntegerScalePresets(int rawScale, double expectedW, double expectedH)
    {
        var (w, h) = ScreenBoundsClamp.GetWindowSize(rawScale);
        Assert.Equal(expectedW, w);
        Assert.Equal(expectedH, h);
    }

    [Fact]
    public void GetDefaultAboveTaskbarPosition_CentersAndRestsOnWorkAreaBottom()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1032);
        var pos = ScreenBoundsClamp.GetDefaultAboveTaskbarPosition(workArea, 2);
        Assert.Equal(620, pos.X);
        Assert.Equal(812, pos.Y);
    }

    [Fact]
    public void ClampToWorkArea_RecoversOffscreenDisconnectedMonitorPosition()
    {
        var primaryWorkArea = new ScreenRect(0, 0, 1920, 1032);
        var savedOnSecondMonitor = new ScreenPoint(2600, 1400);
        var clamped = ScreenBoundsClamp.ClampToWorkArea(savedOnSecondMonitor, primaryWorkArea, 2);
        Assert.Equal(1920 - 680, clamped.X);
        Assert.Equal(1032 - 220, clamped.Y);
    }

    [Fact]
    public void ClampToWorkArea_HandlesNegativeOffscreenCoordinates()
    {
        var primaryWorkArea = new ScreenRect(0, 0, 1366, 728);
        var clamped = ScreenBoundsClamp.ClampToWorkArea(new ScreenPoint(-900, -400), primaryWorkArea, 2);
        Assert.Equal(0, clamped.X);
        Assert.Equal(0, clamped.Y);
    }

    [Theory]
    [InlineData(1, 100, 50, 100, 50)]
    [InlineData(2, 200, 100, 100, 50)]
    [InlineData(3, 300, 150, 100, 50)]
    public void ScreenToVirtual_MapsIdenticallyAcrossScales(int scale, double sx, double sy, double vx, double vy)
    {
        var pt = ScreenBoundsClamp.ScreenToVirtual(sx, sy, scale);
        Assert.Equal(vx, pt.X);
        Assert.Equal(vy, pt.Y);
    }
}
```

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter ScreenBoundsClampTests`  
Expected: FAIL karena `ScreenBoundsClamp` belum didefinisikan.

- [ ] **Step 3: Implementasikan `src/CozyHouse.Core/Domain/ScreenBoundsClamp.cs`**
  - Pastikan `ClampToWorkArea` aman jika `workArea.Width < windowWidth` (mengunci ke `workArea.Left` tanpa nilai `max < min`).

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter ScreenBoundsClampTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Domain/ScreenBoundsClamp.cs tests/CozyHouse.Core.Tests/Domain/ScreenBoundsClampTests.cs
git commit -m "feat: add integer virtual canvas scaling and work-area clamp"
```

---

### Task 3: SQLite Database Initialization & Core Repositories

**Files:**
- Create: `src/CozyHouse.Core/Persistence/HouseDatabase.cs`
- Create: `src/CozyHouse.Core/Persistence/SettingsRepository.cs`
- Create: `src/CozyHouse.Core/Persistence/CharacterStateRepository.cs`
- Test: `tests/CozyHouse.Core.Tests/Persistence/HouseDatabaseTests.cs`
- Test: `tests/CozyHouse.Core.Tests/Persistence/RepositoriesTests.cs`

**Interfaces:**
- Consumes: `RoomId`, `RoomIdExtensions`, `CharacterFsmState`, `OverlaySettings`, `CharacterState`, `ScreenBoundsClamp`
- Produces:
  - `class HouseDatabase(string dbPath)`:
    - `public static string GetDefaultDbPath()` (`%AppData%\CozyTaskbarHouse\data\cozyhouse.db`)
    - `public string DbPath { get; }`
    - `public SqliteConnection OpenConnection()`
    - `public void Initialize()` (membuat direktori induk bila perlu, mengaktifkan `PRAGMA journal_mode=WAL;`, membuat seluruh 12 tabel sesuai Bagian 10 spesifikasi: `settings`, `rooms`, `shop_catalog`, `inventory_items`, `placed_items`, `character_state`, `tasks`, `coin_ledger`, `study_sessions`, `notes`, `books`, `chat_messages`; *seed* 4 ruangan dan 1 baris awal `character_state` secara idempoten)
  - `class SettingsRepository(HouseDatabase database)`:
    - `public OverlaySettings Load()`
    - `public void Save(OverlaySettings settings)`
  - `class CharacterStateRepository(HouseDatabase database)`:
    - `public CharacterState Load()`
    - `public void Save(CharacterState state)`

- [ ] **Step 1: Tulis failing test di `HouseDatabaseTests.cs` dan `RepositoriesTests.cs`**

```csharp
// tests/CozyHouse.Core.Tests/Persistence/HouseDatabaseTests.cs
using CozyHouse.Core.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Persistence;

public sealed class HouseDatabaseTests : IDisposable
{
    private readonly string _tempDb = Path.Combine(Path.GetTempPath(), $"cozyhouse_test_{Guid.NewGuid():N}.db");

    [Fact]
    public void Initialize_CreatesAllTwelveSpecTablesAndIsIdempotent()
    {
        var db = new HouseDatabase(_tempDb);
        db.Initialize();
        db.Initialize();

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';";
        var tables = new HashSet<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) tables.Add(reader.GetString(0));

        string[] expected =
        [
            "settings", "rooms", "shop_catalog", "inventory_items",
            "placed_items", "character_state", "tasks", "coin_ledger",
            "study_sessions", "notes", "books", "chat_messages"
        ];
        foreach (var table in expected) Assert.Contains(table, tables);

        cmd.CommandText = "SELECT COUNT(*) FROM rooms;";
        Assert.Equal(4L, (long)cmd.ExecuteScalar()!);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_tempDb)) File.Delete(_tempDb);
        if (File.Exists(_tempDb + "-wal")) File.Delete(_tempDb + "-wal");
        if (File.Exists(_tempDb + "-shm")) File.Delete(_tempDb + "-shm");
    }
}
```

```csharp
// tests/CozyHouse.Core.Tests/Persistence/RepositoriesTests.cs
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Persistence;

public sealed class RepositoriesTests : IDisposable
{
    private readonly string _tempDb = Path.Combine(Path.GetTempPath(), $"cozyhouse_repo_{Guid.NewGuid():N}.db");
    private readonly HouseDatabase _db;

    public RepositoriesTests()
    {
        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
    }

    [Fact]
    public void SettingsRepository_RoundTripsValidSettings()
    {
        var repo = new SettingsRepository(_db);
        var expected = new OverlaySettings(120, 400, true, 3, RoomId.Kitchen, "starter");
        repo.Save(expected);
        Assert.Equal(expected, repo.Load());
    }

    [Fact]
    public void SettingsRepository_SanitizesCorruptScaleAndRoom()
    {
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT OR REPLACE INTO settings (key, value) VALUES
                ('window_scale', '99'),
                ('start_room', 'invalid_room'),
                ('window_x', 'not-a-number');
                """;
            cmd.ExecuteNonQuery();
        }

        var loaded = new SettingsRepository(_db).Load();
        Assert.Equal(2, loaded.Scale);
        Assert.Equal(RoomId.Bedroom, loaded.StartRoom);
        Assert.False(loaded.HasSavedPosition);
    }

    [Fact]
    public void CharacterStateRepository_ClampsOutOfRangePositionAndUnknownEnums()
    {
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                UPDATE character_state
                SET current_room_id = 'dungeon', fsm_state = 'Flying', pos_x = 9999.0
                WHERE id = 1;
                """;
            cmd.ExecuteNonQuery();
        }

        var state = new CharacterStateRepository(_db).Load();
        Assert.Equal(RoomId.Bedroom, state.CurrentRoomId);
        Assert.Equal(CharacterFsmState.Idle, state.FsmState);
        Assert.InRange(state.PosX, 24f, 316f);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_tempDb)) File.Delete(_tempDb);
        if (File.Exists(_tempDb + "-wal")) File.Delete(_tempDb + "-wal");
        if (File.Exists(_tempDb + "-shm")) File.Delete(_tempDb + "-shm");
    }
}
```

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter "HouseDatabaseTests|RepositoriesTests"`  
Expected: FAIL karena kelas persistence belum ada.

- [ ] **Step 3: Implementasikan `HouseDatabase.cs`, `SettingsRepository.cs`, dan `CharacterStateRepository.cs`**
  - `SettingsRepository` memakai `INSERT OR REPLACE` di dalam transaksi pada tabel key-value `settings` (`window_x`, `window_y`, `has_saved_position`, `window_scale`, `start_room`, `active_character_id`) dengan parsing aman (`double.TryParse` memakai `CultureInfo.InvariantCulture`, `int.TryParse` + `ScreenBoundsClamp.NormalizeScale`, `RoomIdExtensions.FromDbKey`). Bila `window_x`/`window_y` gagal diparse, set `HasSavedPosition = false`.
  - `CharacterStateRepository` memakai `id = 1`, parsing `Enum.TryParse<CharacterFsmState>` (fallback `Idle`), `RoomIdExtensions.FromDbKey` (fallback `Bedroom`), dan `Math.Clamp(posX, 24f, 316f)`.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter "HouseDatabaseTests|RepositoriesTests"`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Persistence tests/CozyHouse.Core.Tests/Persistence
git commit -m "feat: add SQLite schema initialization and sanitized core repositories"
```

---

### Task 4: Autonomous Character Behavior FSM

**Files:**
- Create: `src/CozyHouse.Core/Simulation/IClock.cs`
- Create: `src/CozyHouse.Core/Simulation/IRandomSource.cs`
- Create: `src/CozyHouse.Core/Simulation/CharacterBehaviorFsm.cs`
- Test: `tests/CozyHouse.Core.Tests/Simulation/CharacterBehaviorFsmTests.cs`

**Interfaces:**
- Consumes: `RoomId`, `CharacterFsmState`, `CharacterState`
- Produces:
  - `interface IClock { DateTimeOffset Now { get; } }` + `SystemClock : IClock`
  - `interface IRandomSource { int NextInt(int minInclusive, int maxExclusive); float NextFloat(); }` + `SystemRandomSource : IRandomSource`
  - `class CharacterBehaviorFsm`:
    - Konstanta: `MinFloorX = 24f`, `MaxFloorX = 316f`, `MaxDeltaSeconds = 0.1f`
    - Constructor: `(IClock clock, IRandomSource random, CharacterState? initialState = null)`
    - Properties: `RoomId CurrentRoom { get; }`, `CharacterFsmState CurrentState { get; }`, `float PosX { get; }`, `bool FacingRight { get; }`, `bool IsFocusMode { get; }`
    - Methods:
      - `void Update(float deltaSeconds)`
      - `void SetFocusMode(bool active)` (saat `true`: pindah langsung ke `RoomId.Bedroom`, `CharacterFsmState.Study`, `PosX = 165f`; saat `false`: keluar dari fokus dan kembali ke `Idle` dengan timer transisi pendek)
      - `void TriggerClickReaction()` (beralih singkat ke `Talk` selama ~2 detik bila tidak sedang fokus)
      - `CharacterState ToSnapshot(string activeCharacterId)`

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Simulation/CharacterBehaviorFsmTests.cs`**

```csharp
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using Xunit;

namespace CozyHouse.Core.Tests.Simulation;

public class CharacterBehaviorFsmTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock { public DateTimeOffset Now { get; set; } = now; }
    private sealed class FixedRandom(int nextInt, float nextFloat = 0.5f) : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) => Math.Clamp(nextInt, minInclusive, maxExclusive - 1);
        public float NextFloat() => nextFloat;
    }

    [Fact]
    public void Update_LargeDeltaSpike_ClampsStepAndKeepsCharacterWithinFloorBounds()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(clock, new FixedRandom(0, 0.9f),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Walk, 310f, clock.Now));

        fsm.Update(300f);

        Assert.InRange(fsm.PosX, CharacterBehaviorFsm.MinFloorX, CharacterBehaviorFsm.MaxFloorX);
        Assert.False(float.IsNaN(fsm.PosX));
    }

    [Fact]
    public void SetFocusMode_FromKitchenCook_MovesToBedroomStudy_AndResumesRoamingOnStop()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 14, 0, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(clock, new FixedRandom(0),
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Cook, 100f, clock.Now));

        fsm.SetFocusMode(true);
        Assert.True(fsm.IsFocusMode);
        Assert.Equal(RoomId.Bedroom, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Study, fsm.CurrentState);

        fsm.Update(1.0f);
        Assert.Equal(CharacterFsmState.Study, fsm.CurrentState);

        fsm.SetFocusMode(false);
        Assert.False(fsm.IsFocusMode);
        Assert.Equal(CharacterFsmState.Idle, fsm.CurrentState);

        for (int i = 0; i < 120; i++) fsm.Update(0.1f);
        Assert.NotEqual(CharacterFsmState.Study, fsm.CurrentState);
    }

    [Fact]
    public void Update_LateNightHour_TransitionsTowardBedroomSleep()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 23, 30, 0, TimeSpan.Zero));
        var fsm = new CharacterBehaviorFsm(clock, new FixedRandom(0, 0.05f),
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 160f, clock.Now));

        for (int i = 0; i < 100; i++) fsm.Update(0.1f);

        Assert.Equal(RoomId.Bedroom, fsm.CurrentRoom);
        Assert.Equal(CharacterFsmState.Sleep, fsm.CurrentState);
    }
}
```

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter CharacterBehaviorFsmTests`  
Expected: FAIL karena kelas simulasi belum ada.

- [ ] **Step 3: Implementasikan `IClock.cs`, `IRandomSource.cs`, dan `CharacterBehaviorFsm.cs`**
  - Jadwal waktu lokal: jam `22:00–05:59` memilih `Sleep` di `Bedroom` dengan bobot tinggi; jam makan (`07–08`, `12–13`, `18–19`) memberi bobot tinggi ke `Cook`/`Eat` di `Kitchen`; jam lain bervariasi antara `Walk`, `Idle`, `Study`, `TendGarden`, dan pindah ruangan.
  - Saat `Walk`, gerak horizontal dengan kecepatan ~28 px/detik menuju `targetX` di dalam `[MinFloorX, MaxFloorX]`.
  - Selalu potong `deltaSeconds = Math.Clamp(deltaSeconds, 0f, MaxDeltaSeconds)` di awal `Update`.
  - Pastikan saat `SetFocusMode(false)`, karakter masuk `Idle` dan transisi berikutnya memilih aksi non-`Study` saat acak pertama agar tidak terlihat terjebak.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter CharacterBehaviorFsmTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Simulation/IClock.cs src/CozyHouse.Core/Simulation/IRandomSource.cs src/CozyHouse.Core/Simulation/CharacterBehaviorFsm.cs tests/CozyHouse.Core.Tests/Simulation/CharacterBehaviorFsmTests.cs
git commit -m "feat: add autonomous local character behavior FSM"
```

---

### Task 5: Procedural Animator & Pixel Particle System

**Files:**
- Create: `src/CozyHouse.Core/Simulation/ProceduralAnimator.cs`
- Test: `tests/CozyHouse.Core.Tests/Simulation/ProceduralAnimatorTests.cs`

**Interfaces:**
- Consumes: `CharacterFsmState`, `ProceduralPose`, `ParticleSnapshot`, `ParticleKind`
- Produces:
  - `class ProceduralAnimator`:
    - `public void TriggerSquashImpulse()`
    - `public ProceduralPose Update(float deltaSeconds, CharacterFsmState state, bool facingRight)`
    - Batasan fisik: `dt` dipotong `<= 0.1f`; `OffsetY` napas di dalam `[-1.5f, 1.5f]` piksel virtual; `TiltDegrees` saat `Walk` di dalam `[-3.5f, 3.5f]`; `ScaleX` dan `ScaleY` selalu positif dan terbatas `[0.85f, 1.15f]`; partikel dipancarkan sesuai state (`Sleep` -> `Zzz`, `Cook` -> `Steam`, `Talk` -> `Heart`, `Study` -> `Sparkle`).

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Simulation/ProceduralAnimatorTests.cs`**

```csharp
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using Xunit;

namespace CozyHouse.Core.Tests.Simulation;

public class ProceduralAnimatorTests
{
    [Fact]
    public void Update_HugeDelta_ProducesFiniteBoundedPose()
    {
        var animator = new ProceduralAnimator();
        animator.TriggerSquashImpulse();
        var pose = animator.Update(300f, CharacterFsmState.Walk, true);

        Assert.True(float.IsFinite(pose.OffsetY) && Math.Abs(pose.OffsetY) <= 1.5f);
        Assert.True(float.IsFinite(pose.TiltDegrees) && Math.Abs(pose.TiltDegrees) <= 3.5f);
        Assert.InRange(pose.ScaleX, 0.85f, 1.15f);
        Assert.InRange(pose.ScaleY, 0.85f, 1.15f);
    }

    [Theory]
    [InlineData(CharacterFsmState.Sleep, ParticleKind.Zzz)]
    [InlineData(CharacterFsmState.Cook, ParticleKind.Steam)]
    [InlineData(CharacterFsmState.Talk, ParticleKind.Heart)]
    [InlineData(CharacterFsmState.Study, ParticleKind.Sparkle)]
    public void Update_EmitsStateSpecificParticles(CharacterFsmState state, ParticleKind expected)
    {
        var animator = new ProceduralAnimator();
        ProceduralPose pose = animator.Update(0.05f, state, true);
        for (int i = 0; i < 30; i++) pose = animator.Update(0.1f, state, true);

        Assert.Contains(pose.Particles, p => p.Kind == expected);
    }
}
```

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter ProceduralAnimatorTests`  
Expected: FAIL karena `ProceduralAnimator` belum ada.

- [ ] **Step 3: Implementasikan `src/CozyHouse.Core/Simulation/ProceduralAnimator.cs`**
  - Gerak napas sinus (`MathF.Sin(time * 2.2f)`) menggeser `OffsetY` maksimal 1 piksel virtual; impuls *squash-and-stretch* meluruh eksponensial kembali ke `(1, 1)`; maksimum 8 partikel aktif agar alokasi tetap ringan.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter ProceduralAnimatorTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Simulation/ProceduralAnimator.cs tests/CozyHouse.Core.Tests/Simulation/ProceduralAnimatorTests.cs
git commit -m "feat: add procedural character animator and pixel particles"
```

---

### Task 6: House State Engine, Room Hotspots & Adaptive Tick Loop

**Files:**
- Create: `src/CozyHouse.Core/Simulation/HouseStateEngine.cs`
- Test: `tests/CozyHouse.Core.Tests/Simulation/HouseStateEngineTests.cs`

**Interfaces:**
- Consumes: `RoomId`, `RoomDefinition`, `FurnitureHotspot`, `CharacterState`, `ProceduralPose`, `HitTestResult`, `HitTargetKind`, `ScreenBoundsClamp`, `CharacterBehaviorFsm`, `ProceduralAnimator`
- Produces:
  - `class HouseStateEngine`:
    - Constructor: `(IClock clock, IRandomSource random, RoomId startRoom, CharacterState? initialCharacter = null)`
    - Properties: `RoomId ActiveViewedRoom { get; }`, `RoomId CharacterRoom { get; }`, `bool IsCharacterInViewedRoom { get; }`, `CharacterFsmState CharacterState { get; }`, `float CharacterPosX { get; }`, `ProceduralPose CurrentPose { get; }`, `IReadOnlyList<RoomDefinition> Rooms { get; }`
    - Methods:
      - `RoomDefinition GetRoom(RoomId id)`
      - `void SwitchViewedRoom(RoomId room)`
      - `void Tick(float deltaSeconds)`
      - `void SetFocusMode(bool active)` (juga memindahkan `ActiveViewedRoom` ke `RoomId.Bedroom` bila `active == true`)
      - `HitTestResult HitTest(double screenX, double screenY, int scale)` (cek karakter terlebih dulu bila sedang berada di ruangan aktif, lalu *hotspot* furnitur di `ActiveViewedRoom`; bila tidak kena atau di area langit/luar kanvas kembalikan `HitTargetKind.None`)
      - `void HandleCharacterClicked()` (memanggil `TriggerClickReaction()` dan `TriggerSquashImpulse()`)
      - `static int GetTargetFps(bool isHidden, double secondsSinceInteraction)` (`0` bila hidden, `60` bila `< 5.0` detik, `15` bila `>= 5.0` detik)
      - `CharacterState CaptureCharacterState(string activeCharacterId)`
  - Hotspot furnitur bawaan:
    - `Bedroom`: `bookshelf` (`"Lemari Buku"`), `study_desk` (`"Meja Belajar"`), `bed` (`"Kasur"`), `wall_clock` (`"Jam Dinding"`)
    - `Kitchen`: `stove` (`"Kompor"`), `dining_table` (`"Meja Makan"`)
    - `Living`: `sofa` (`"Sofa"`), `note_board` (`"Papan Notes"`)
    - `Garden`: `garden_plants` (`"Tanaman"`)

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Simulation/HouseStateEngineTests.cs`**

```csharp
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using Xunit;

namespace CozyHouse.Core.Tests.Simulation;

public class HouseStateEngineTests
{
    private sealed class FakeClock(DateTimeOffset now) : IClock { public DateTimeOffset Now => now; }
    private sealed class FixedRandom : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public float NextFloat() => 0.5f;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void HitTest_BookshelfInBedroom_MatchesAcrossAllIntegerScales(int scale)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Bedroom,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 80f, clock.Now));

        var shelf = engine.GetRoom(RoomId.Bedroom).Hotspots.First(h => h.Id == "bookshelf");
        double sx = (shelf.Bounds.X + shelf.Bounds.Width / 2.0) * scale;
        double sy = (shelf.Bounds.Y + shelf.Bounds.Height / 2.0) * scale;

        var hit = engine.HitTest(sx, sy, scale);
        Assert.Equal(HitTargetKind.Furniture, hit.Kind);
        Assert.Equal("bookshelf", hit.TargetId);
    }

    [Fact]
    public void HitTest_TopTransparentMarginAndOutOfBounds_ReturnsNone()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var engine = new HouseStateEngine(clock, new FixedRandom(), RoomId.Bedroom);

        Assert.Equal(HitTargetKind.None, engine.HitTest(340, 2, 2).Kind);
        Assert.Equal(HitTargetKind.None, engine.HitTest(-10, 100, 2).Kind);
        Assert.Equal(HitTargetKind.None, engine.HitTest(900, 100, 2).Kind);
    }

    [Theory]
    [InlineData(true, 0.0, 0)]
    [InlineData(false, 1.5, 60)]
    [InlineData(false, 6.0, 15)]
    public void GetTargetFps_ReturnsExpectedAdaptiveRate(bool hidden, double idleSeconds, int expectedFps)
    {
        Assert.Equal(expectedFps, HouseStateEngine.GetTargetFps(hidden, idleSeconds));
    }
}
```

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter HouseStateEngineTests`  
Expected: FAIL karena `HouseStateEngine` belum ada.

- [ ] **Step 3: Implementasikan `src/CozyHouse.Core/Simulation/HouseStateEngine.cs`**
  - Margin atas transparan untuk ruang kepala/partikel di atas atap: `y = 0..11` selalu kosong/tanpa *hotspot* (atap rumah mulai di `y = 12`).
  - Lantai ruangan berada di `FloorY = 90`, `FloorLeftX = 24`, `FloorRightX = 316`.
  - Pastikan semua koordinat *hotspot* furnitur tidak tumpang tindih satu sama lain dan konsisten dengan `PlaceholderPixelAssets` di Task 7.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter HouseStateEngineTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Simulation/HouseStateEngine.cs tests/CozyHouse.Core.Tests/Simulation/HouseStateEngineTests.cs
git commit -m "feat: add house state engine, room hotspots, and adaptive FPS policy"
```

---

### Task 7: Warm Cozy Pixel-Art Palette, Placeholder Assets & SkiaSharp Scene Renderer

**Files:**
- Create: `src/CozyHouse.App/Rendering/MasterPalette.cs`
- Create: `src/CozyHouse.App/Rendering/PlaceholderPixelAssets.cs`
- Create: `src/CozyHouse.App/Rendering/HouseSceneRenderer.cs`
- Create: `tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj`
- Create: `tests/CozyHouse.App.Tests/Rendering/HouseSceneRendererTests.cs`

**Interfaces:**
- Consumes: `HouseStateEngine`, `RoomId`, `CharacterFsmState`, `ProceduralPose`, `ParticleKind`, `ScreenBoundsClamp`
- Produces:
  - `static class MasterPalette`: 36 warna hangat *warm cozy pixel art* sebagai `SKColor`, termasuk `Outline = #1E1310`, `WoodDark`, `WoodMid`, `WoodLight`, `WallWarm`, `LampGlow`, `WindowSky`, `GardenGreen`, `CharacterHair`, `CharacterDress`.
  - `static class PlaceholderPixelAssets`: menggambar furnitur dan karakter chibi orisinal dengan garis tepi 1 px `MasterPalette.Outline` (menggunakan `SKPaint` tanpa *anti-aliasing*: `IsAntialias = false`).
  - `sealed class HouseSceneRenderer : IDisposable`:
    - `public const int Width = 340;`
    - `public const int Height = 110;`
    - `public SKBitmap RenderFrame(HouseStateEngine engine, string? speechBubbleText = null)` (menggambar ke satu `SKBitmap(340, 110, SKColorType.Bgra8888, SKAlphaType.Premul)` yang dipakai ulang; baris atas `y = 0..10` di luar *speech bubble* dan partikel harus tetap `alpha == 0` agar area luar atap tembus klik).

- [ ] **Step 1: Buat `tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj` dan daftarkan ke solution**
  - `net9.0-windows`, `UseWPF=true`, `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`, referensi `src/CozyHouse.App/CozyHouse.App.csproj`.
  - Tambahkan ke `CozyTaskbarHouse.sln` dengan `dotnet sln add`.

- [ ] **Step 2: Tulis failing test di `tests/CozyHouse.App.Tests/Rendering/HouseSceneRendererTests.cs`**

```csharp
using CozyHouse.App.Rendering;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using SkiaSharp;
using Xunit;

namespace CozyHouse.App.Tests.Rendering;

public class HouseSceneRendererTests
{
    private sealed class FixedClock : IClock { public DateTimeOffset Now => new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero); }
    private sealed class FixedRandom : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public float NextFloat() => 0.5f;
    }

    [Fact]
    public void RenderFrame_Produces340x110BufferWithTransparentTopMarginAndSolidFloor()
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Bedroom);
        using var renderer = new HouseSceneRenderer();
        var frame = renderer.RenderFrame(engine);

        Assert.Equal(340, frame.Width);
        Assert.Equal(110, frame.Height);
        Assert.Equal(0, frame.GetPixel(4, 2).Alpha);
        Assert.Equal(255, frame.GetPixel(170, 95).Alpha);
    }

    [Theory]
    [InlineData(RoomId.Kitchen)]
    [InlineData(RoomId.Living)]
    [InlineData(RoomId.Bedroom)]
    [InlineData(RoomId.Garden)]
    public void RenderFrame_AllFourRoomsUseMasterOutlineColor(RoomId room)
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), room);
        using var renderer = new HouseSceneRenderer();
        var frame = renderer.RenderFrame(engine);

        bool hasOutline = false;
        for (int y = 12; y < 105 && !hasOutline; y++)
            for (int x = 10; x < 330 && !hasOutline; x++)
                if (frame.GetPixel(x, y) == MasterPalette.Outline) hasOutline = true;

        Assert.True(hasOutline);
    }
}
```

- [ ] **Step 3: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj`  
Expected: FAIL karena kelas rendering belum ada.

- [ ] **Step 4: Implementasikan `MasterPalette.cs`, `PlaceholderPixelAssets.cs`, dan `HouseSceneRenderer.cs`**
  - Gunakan satu instance `SKBitmap` dan `SKCanvas` yang di-`Clear(SKColors.Transparent)` setiap frame untuk mencegah alokasi bitmap berulang (hemat RAM).
  - Margin kiri/kanan luar dinding (`x = 0..7` dan `x = 332..339`) serta margin atas atap (`y = 0..11`) dibiarkan transparan (`alpha = 0`) agar efek rumah melayang di atas taskbar tampak rapi dan tembus klik.
  - Gambar tiap hotspot furnitur persis pada `Bounds` dari `HouseStateEngine.GetRoom(...)` sehingga area klik dan visual selalu selaras.
  - Bila `speechBubbleText` tidak null, gambar balon teks piksel ringkas di atas posisi karakter (terjepit aman di dalam `0..340`).

- [ ] **Step 5: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj`  
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add CozyTaskbarHouse.sln src/CozyHouse.App/Rendering tests/CozyHouse.App.Tests
git commit -m "feat: add warm cozy pixel palette, placeholder assets, and SkiaSharp renderer"
```

---

### Task 8: Transparent Click-Through Draggable Overlay Window, HUD & System Tray

**Files:**
- Create: `src/CozyHouse.App/Rendering/PixelCanvasControl.cs`
- Create: `src/CozyHouse.App/Overlay/OverlayWindow.xaml`
- Create: `src/CozyHouse.App/Overlay/OverlayWindow.xaml.cs`
- Create: `src/CozyHouse.App/Overlay/TrayIconController.cs`
- Create: `src/CozyHouse.App/App.xaml`
- Create: `src/CozyHouse.App/App.xaml.cs`

**Interfaces:**
- Consumes: `HouseDatabase`, `SettingsRepository`, `CharacterStateRepository`, `HouseStateEngine`, `HouseSceneRenderer`, `ScreenBoundsClamp`, `SystemClock`, `SystemRandomSource`
- Produces:
  - `class PixelCanvasControl : FrameworkElement`:
    - Menyimpan satu `WriteableBitmap(340, 110, 96, 96, PixelFormats.Pbgra32, null)`.
    - `public void Present(SKBitmap bitmap, int scale)` (salin buffer piksel dengan `WritePixels` tanpa alokasi ulang).
    - Override `HitTestCore(PointHitTestParameters)` agar mengembalikan `null` saat `alpha` piksel pada posisi klik bernilai `0` (click-through akurat per piksel).
  - `class OverlayWindow : Window`:
    - `WindowStyle="None"`, `AllowsTransparency="True"`, `Background="Transparent"`, `Topmost="True"`, `ShowInTaskbar="False"`, `ResizeMode="NoResize"`.
    - Bar HUD bawah ringkas dengan 4 tab teks ruangan (`Dapur`, `Ruang Utama`, `Kamar`, `Taman`, plus titik penanda kuning di tab lokasi karakter bila berbeda dari ruangan aktif) dan tombol ikon ber-*tooltip* (`Fokus`, `Chat`, `Shop`, `Dekor`, `Set`, `Geser`, `Sembunyikan`).
    - Timer `DispatcherTimer` adaptif memakai `HouseStateEngine.GetTargetFps(isHidden, idleSeconds)`.
    - `DragMove()` dari tombol `Geser` atau klik-seret area bingkai HUD; posisi tersimpan otomatis ke `SettingsRepository` setelah selesai digeser.
    - Saat klik karakter -> reaksi *talk* + *squash* + balon bicara; saat klik furnitur -> balon bicara info fitur M2/M3 sementara; saat klik tombol aksi M2–M4 -> balon bicara singkat penanda milestone.
    - `SetScale(int scale)`, `ResetPosition()`, `SetHiddenState(bool hidden)`.
  - `class TrayIconController : IDisposable`:
    - Ikon *System Tray* dengan menu: `Tampilkan / Sembunyikan`, `Skala 1x`, `Skala 2x`, `Skala 3x`, `Reset Posisi di Atas Taskbar`, `Keluar`.
  - `App.xaml` / `App.xaml.cs`: inisialisasi database di `%AppData%\CozyTaskbarHouse\data\cozyhouse.db`, muat pengaturan dan status karakter, *clamp* posisi ke `SystemParameters.WorkArea`, simpan posisi & status karakter saat aplikasi ditutup.

- [ ] **Step 1: Implementasikan `PixelCanvasControl.cs`**
  - Set `RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor)` agar tidak kabur saat direntangkan ke `2x` atau `3x`.
  - Simpan salinan byte *alpha* tipis (`byte[340 * 110]`) saat `Present` agar `HitTestCore` berjalan dalam waktu `O(1)` tanpa mengunci `WriteableBitmap`.

- [ ] **Step 2: Implementasikan `OverlayWindow.xaml` dan `OverlayWindow.xaml.cs`**
  - Gunakan warna dari *Master Palette* untuk bar HUD bawah (cokelat kayu gelap `#2B1B17`, garis tepi `#1E1310`, teks krem hangat `#F2DEC4`, aksen aktif kuning lampu `#F2C96B`).
  - Tinggi HUD kompak (~28 px di bawah kanvas) dan teruskan nilai `hudHeight` ke parameter `extraHeight` pada `ScreenBoundsClamp.GetDefaultAboveTaskbarPosition` serta `ClampToWorkArea` agar bagian bawah bar HUD tidak terpotong taskbar Windows.

- [ ] **Step 3: Implementasikan `TrayIconController.cs`, `App.xaml`, dan `App.xaml.cs`**
  - Gunakan ikon sederhana buatan kode (`Bitmap` -> `Icon.FromHandle`) dengan warna hangat sehingga tidak butuh file `.ico` eksternal.
  - Pastikan semua event `TrayIconController` dibersihkan dengan `Dispose()` saat keluar agar tidak meninggalkan ikon hantu di *System Tray*.

- [ ] **Step 4: Build dan jalankan seluruh test otomatis**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug; dotnet test CozyTaskbarHouse.sln -c Debug`  
Expected: Build berhasil (0 error) dan seluruh test di `CozyHouse.Core.Tests` serta `CozyHouse.App.Tests` PASS.

- [ ] **Step 5: Uji manual desktop & pengukuran RAM (Gerbang Lulus M1)**
  - Jalankan `dotnet run --project src/CozyHouse.App/CozyHouse.App.csproj -c Release` (atau start `.exe` hasil build Release) di latar belakang lalu cek:
    1. Jendela muncul tepat di atas taskbar tanpa bingkai, piksel tajam.
    2. Klik di area transparan di atas atap rumah menembus ke aplikasi di belakangnya.
    3. Geser jendela lewat handle `Geser`, tutup, buka lagi -> posisi terakhir tetap tersimpan.
    4. Pindah tab `Dapur`, `Ruang Utama`, `Kamar`, `Taman` -> titik penanda muncul di tab ruangan tempat karakter berada.
    5. Klik karakter -> reaksi *talk* + *squash* + balon bicara muncul; klik lemari buku/meja -> balon bicara info M2 muncul.
    6. Klik `Sembunyikan` -> masuk *System Tray* dan *render loop* berhenti; klik ikon Tray -> tampil kembali.
    7. Ukur `WorkingSet64` proses `CozyHouse.App` saat *idle* 30 detik memakai PowerShell `Get-Process CozyHouse.App | Select-Object Name, @{N='RAM_MB';E={[math]::Round($_.WorkingSet64/1MB,1)}}`. Target lulus: `<= 65 MB` saat *idle* dan `< 40 MB` saat disembunyikan.

- [ ] **Step 6: Commit**

```bash
git add src/CozyHouse.App
git commit -m "feat: implement transparent click-through overlay, HUD, and system tray"
```

---

## Self-Review (Checklist Internal)

1. **Cakupan spesifikasi M1:** Seluruh item M1 pada Bagian 11 spesifikasi tercakup (proyek `.NET 9 WPF + SkiaSharp`, *overlay* transparan & *click-through*, geser bebas + simpan posisi, *System Tray*, 4 ruangan navigasi tombol, karakter placeholder orisinal, `CharacterBehaviorFSM`, `ProceduralAnimator`, SQLite 12 tabel, gerbang RAM `<= 65 MB`). Kontrak Fase 2 (`ISocialSyncService`) disiapkan di Task 1.
2. **Pemisahan langkah:** Setiap task berdiri sendiri dengan siklus test gagal -> implementasi minimal -> test lulus -> commit. Tidak ada instruksi samar seperti "TBD" atau "tangani edge case".
3. **Konsistensi tipe & nama:** `RoomId`, `CharacterFsmState`, `ScreenBoundsClamp`, `HouseDatabase`, `SettingsRepository`, `CharacterStateRepository`, `CharacterBehaviorFsm`, `ProceduralAnimator`, `HouseStateEngine`, `MasterPalette`, `HouseSceneRenderer`, `PixelCanvasControl`, `OverlayWindow`, dan `TrayIconController` konsisten di seluruh blok **Interfaces**, kode test, dan struktur file.
4. **Review Focus:** Kelima kasus tepi (monitor kedua dicabut, data SQLite korup, lonjakan `dt = 300f`, pemetaan skala klik `1x/2x/3x` & area langit kosong, perpindahan mode fokus lintas ruangan) semuanya memiliki test eksplisit di Task 2, 3, 4, 5, dan 6.
5. **Proporsi dokumen:** Rencana berfokus pada kontrak, nama file, signature, dan assertions pengujian tanpa menyalin isi penuh kelas implementasi.
