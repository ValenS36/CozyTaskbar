# Cozy Taskbar House (Milestone 4: Shop, Dekorasi, Custom Karakter & Audit RAM) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Membangun Milestone 4 dari Cozy Taskbar House: katalog & toko dekorasi (**Shop**) memakai koin hasil *task* AI/sesi belajar, sistem tata letak **Dekor** berbasis slot (`wall`, `floor`, `tabletop`) yang langsung tergambar di kanvas `340 × 110 px`, pemuat paket karakter *custom* (`character.json` + *sprite sheet* PNG siap untuk aset Raiden Mei milik pengguna, dengan *fallback* otomatis ke `idle.png` dan hanya memuat 1 karakter aktif di RAM), skrip bantu anti-slop `tools/pixel-normalize/pixel_normalize.py` (memakai Pillow `13.0.0` yang sudah terpasang), panduan pemasangan karakter custom, serta audit akhir build & RAM Fase 1.

**Architecture:** Domain dekorasi, slot ruangan, repository `shop_catalog`/`inventory_items`/`placed_items`, transaksi pembelian atomik (`ShopAndDecorService`), serta validasi manifest `character.json` (`CharacterPackManifest` & `CharacterPackCatalog`) berada di `src/CozyHouse.Core` (`net9.0`, dapat diuji 100% tanpa WPF). Pemuatan *bitmap* `SkiaSharp` aktif tunggal (`ActiveCharacterSpriteSet`), render item dekorasi & *sprite sheet*, serta UI `ShopAndDecorWindow` dan tab **Karakter** di `SettingsWindow` berada di `src/CozyHouse.App`. Skrip `pixel_normalize.py` berdiri terpisah di `tools/pixel-normalize/` dan mengunci tepat 36 warna `MasterPalette`.

**Tech Stack:** C# / .NET 9 (`net9.0` & `net9.0-windows`), WPF (`SoftwareOnly`), `SkiaSharp` (`4.159.0`), `Microsoft.Data.Sqlite` (`9.0.23`), `System.Text.Json`, Python + Pillow (`13.0.0`, sudah terpasang), xUnit. Tidak ada paket NuGet baru.

**Spec:** [docs/superpowers/specs/2026-12-27-cozy-taskbar-house-design.md](../../specs/2026-12-27-cozy-taskbar-house-design.md) *(Milestone 4 dari 5; penutup Fase 1 lokal sebelum M5 Online.)*

## Global Constraints

- **Platform & build:** Windows 10/11, `.NET SDK 9.0.301` (`net9.0` / `net9.0-windows`), *framework-dependent build* `win-x64` tanpa hardcode `<RuntimeIdentifier>` di `.csproj` (kirim `-r win-x64` saat *publish*).
- **Tanpa paket NuGet baru & hemat RAM:** Nol paket baru, nol `WebView2`, nol `System.Windows.Forms`/`System.Drawing`. Hanya **1** set *sprite sheet* karakter aktif yang berada di memori (`SKBitmap` karakter lama langsung di-`Dispose()` saat berganti karakter). Target RAM *idle* tetap `<= 65 MB` *Private Working Set* (baseline M3 `24.18 MB`).
- **Aset:** Tidak menyertakan aset berhak cipta pihak ketiga (seperti sprite resmi Raiden Mei) di repositori. Proyek menyertakan karakter placeholder orisinal `"starter"` dan panduan lengkap agar pengguna menaruh paket Raiden Mei pribadi ke `%AppData%\CozyTaskbarHouse\data\characters\raiden-mei\`.
- **Master Palette & click-through:** Semua dekorasi placeholder menggunakan tepat 36 warna `MasterPalette` dengan garis tepi 1 px `#1E1310`, tetap berada di dalam area interior `[8..332] × [12..90]` sehingga margin transparan *click-through* tetap `alpha == 0`.
- **Validasi `character.json` (Spec Bagian 9):**
  - `id` hanya `^[a-z0-9-]+$`.
  - `frame_width` dan `frame_height` dalam rentang `32..512` px.
  - `idle.png` wajib; animasi opsional (`walk`, `cook`, `eat`, `study`, `sleep`, `talk`) yang kosong atau hilang otomatis memakai `idle.png` sebagai *fallback* dengan pesan peringatan.
  - Jalur file gambar tidak boleh keluar dari folder paket karakter (anti *path traversal*).
- **Skema database:** Memakai tabel `shop_catalog`, `inventory_items`, `placed_items`, `coin_ledger`, dan `settings` yang sudah ada di `HouseDatabase.cs` tanpa mengubah kolom.

## Review Focus

Lima kasus tepi yang dikunci langsung dengan pengujian pada task pemiliknya:

1. **Pembelian dekorasi atomik & saldo kurang:** `BuyItem` dengan saldo koin tidak cukup atau ID tidak dikenal harus ditolak tanpa mengubah `coin_ledger` maupun `inventory_items`, dan dua pembelian bersamaan saat saldo hanya cukup untuk 1 item hanya boleh berhasil sekali *(diuji di Task 1)*.
2. **Ketidaksesuaian lapisan/ruangan saat memasang dekorasi:** Memasang item `wall` ke slot `floor`, memasang item khusus `Dapur` di `Kamar`, atau memasang item yang belum dimiliki harus ditolak cleanly tanpa menimpa dekorasi lama *(diuji di Task 1)*.
3. **Paket karakter custom rusak, *path traversal*, atau animasi parsial:** `character.json` dengan `id = "../evil"`, `file = "../secret.png"`, `frame_width = 1024`, JSON korup, atau `idle.png` hilang harus ditolak dengan pesan error jelas; sedangkan paket yang hanya punya `idle.png` tetap lolos dengan *fallback* otomatis untuk 6 animasi lainnya *(diuji di Task 2)*.
4. **Kebocoran bitmap saat ganti karakter & margin *click-through* dekorasi:** Berpindah karakter di `ActiveCharacterSpriteSet` harus men-`Dispose()` seluruh `SKBitmap` lama; seluruh item dekorasi yang terpasang di semua slot 4 ruangan harus menjaga margin `x < 8`, `x >= 332`, `y < 12` tetap `alpha == 0` *(diuji di Task 3)*.
5. **Integritas output `pixel_normalize.py`:** Hasil normalisasi gambar uji ber-alpha semi-transparan dan warna acak harus berukuran persis sesuai grid target, hanya berisi `alpha` `0` atau `255`, dan seluruh piksel buram termasuk di dalam 36 warna `MasterPalette` *(diuji di Task 6)*.

---

## Struktur File

```text
src/
  CozyHouse.Core/
    Domain/
      DecorModels.cs                       # Enum DecorLayer, record ShopItem, InventoryItem, PlacedItem, DecorSlot
      CharacterPackModels.cs               # Record CharacterPackManifest, CharacterAnimationDef, LoadedCharacterPackInfo
    Persistence/
      CoinLedgerRepository.cs              # (Modify) tambah ReasonShopPurchase = "shop_purchase"
      DecorRepository.cs                   # Seed 12 item shop_catalog + CRUD inventory_items & placed_items
    Decor/
      DecorSlots.cs                        # Definisi slot wall/floor/tabletop non-overlap per ruangan (4 ruangan)
      ShopAndDecorService.cs               # BuyItem atomik (BEGIN IMMEDIATE), PlaceItem validasi slot/layer/room, RemoveItem
    Characters/
      CharacterPackValidator.cs            # Validasi manifest character.json, regex id, path traversal, dimensi PNG header
      CharacterPackScanner.cs              # Pindai %AppData%\CozyTaskbarHouse\data\characters\ + daftar valid/error
  CozyHouse.App/
    Rendering/
      ActiveCharacterSpriteSet.cs          # Load/Cache/Dispose SKBitmap 1 karakter aktif + fallback ke idle
      PlaceholderDecorRenderer.cs          # Gambar 12 dekorasi placeholder pixel art (MasterPalette, #1E1310)
      HouseSceneRenderer.cs                # (Modify) terima placedItems opsional + ActiveCharacterSpriteSet opsional
    Decor/
      ShopAndDecorWindow.xaml(.cs)         # UI tab Shop (beli dengan koin) & tab Dekor (pasang/lepas per slot)
    Settings/
      SettingsWindow.xaml(.cs)             # (Modify) tambah bagian Karakter Custom (pilih, Refresh, Pakai Persona)
    Overlay/
      OverlayWindow.xaml.cs                # (Modify) wire ShopButton & DecorButton, refresh placedItems & karakter aktif
    App.xaml.cs                            # (Modify) inisialisasi DecorService, SpriteSet, Scanner, wiring M4, audit cleanup
tools/
  pixel-normalize/
    pixel_normalize.py                     # Skrip anti-slop (downscale grid, binary alpha, quantize 36 warna MasterPalette)
docs/
  custom-character-guide.md                # Panduan pasang karakter custom (template Raiden Mei) + cara pakai pixel-normalize
tests/
  CozyHouse.Core.Tests/
    Decor/
      ShopAndDecorServiceTests.cs
    Characters/
      CharacterPackValidatorTests.cs
  CozyHouse.App.Tests/
    Rendering/
      CustomCharacterAndDecorRenderTests.cs
```

---

### Task 1: Decor Models, Seeded Catalog, `DecorSlots` & Atomic `ShopAndDecorService`

**Files:**
- Create: `src/CozyHouse.Core/Domain/DecorModels.cs`
- Create: `src/CozyHouse.Core/Decor/DecorSlots.cs`
- Create: `src/CozyHouse.Core/Persistence/DecorRepository.cs`
- Create: `src/CozyHouse.Core/Decor/ShopAndDecorService.cs`
- Modify: `src/CozyHouse.Core/Persistence/CoinLedgerRepository.cs` (tambah `public const string ReasonShopPurchase = "shop_purchase";`)
- Test: `tests/CozyHouse.Core.Tests/Decor/ShopAndDecorServiceTests.cs`

**Interfaces:**
- Consumes: `HouseDatabase`, `CoinLedgerRepository`, `IClock`, `RoomId`, `VirtualRect`
- Produces:
  - `enum DecorLayer { Wall, Floor, Tabletop }`
  - `sealed record ShopItem(string ItemId, string Name, string RoomScope, DecorLayer Layer, int PriceCoins, string SpriteKey, bool IsDefault)` (`RoomScope`: `"all"` atau DB key ruangan seperti `"kitchen"`, `"living"`, `"bedroom"`, `"garden"`).
  - `sealed record InventoryItem(string ItemId, int Quantity, DateTimeOffset AcquiredAt)`
  - `sealed record PlacedItem(long Id, RoomId RoomId, string ItemId, string SlotId, DecorLayer Layer, float PosX, float PosY, int ZIndex)`
  - `sealed record DecorSlot(string SlotId, string Label, RoomId RoomId, DecorLayer Layer, VirtualRect Bounds, int ZIndex)`
  - `sealed record DecorOperationResult(bool IsSuccess, string? ErrorMessage)`
  - `static class DecorSlots`: `IReadOnlyList<DecorSlot> GetSlotsForRoom(RoomId room)`, `DecorSlot? FindSlot(RoomId room, string slotId)` (semua slot berada di `[10..330] × [14..90]`, minimal 2 slot `wall`, 2 slot `floor`, 1 slot `tabletop` per ruangan bila cocok; untuk `Garden`, slot `floor`/`wall` pagar dan pot).
  - `class DecorRepository(HouseDatabase database)`: `void SeedDefaultCatalog()` (12 item *warm cozy* harga `20–60` koin, `INSERT OR IGNORE`), `IReadOnlyList<ShopItem> ListCatalog(RoomId? room = null, DecorLayer? layer = null)`, `ShopItem? GetCatalogItem(string itemId)`, `IReadOnlyList<InventoryItem> ListInventory()`, `IReadOnlyList<PlacedItem> ListPlacedItems(RoomId? room = null)`, internal transaction overloads untuk `AddInventoryItem`, `GetInventoryQuantity`, `UpsertPlacedItemInSlot`, `RemovePlacedItemInSlot`.
  - `class ShopAndDecorService(HouseDatabase database, DecorRepository decorRepo, CoinLedgerRepository coinLedger, IClock clock)`:
    - `DecorOperationResult BuyItem(string itemId)` (transaksi `BEGIN IMMEDIATE`: cek item katalog, cek saldo `>= PriceCoins`, tulis `coin_ledger` `-PriceCoins` dengan `ReasonShopPurchase`, tambah `inventory_items` `+1`).
    - `DecorOperationResult PlaceItem(RoomId roomId, string slotId, string itemId)` (validasi slot ada, item dimiliki, `Layer` cocok, `RoomScope` cocok `"all"` atau `roomId.ToDbKey()`, jumlah terpasang `< quantity` kecuali mengganti slot sama).
    - `bool ClearSlot(RoomId roomId, string slotId)`
    - `IReadOnlyList<PlacedItem> GetPlacedItems(RoomId roomId)`
    - `int GetCoinBalance()`

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Decor/ShopAndDecorServiceTests.cs`**
  - Uji: `SeedDefaultCatalog()` bersifat idempoten dan menanam 12 item dengan harga `20..60` koin.
  - Uji: `BuyItem` berhasil memotong saldo koin di `coin_ledger` (`ReasonShopPurchase`, delta negatif) dan menambah `inventory_items`; gagal bila saldo kurang atau `itemId` tidak ada tanpa mengubah DB.
  - Uji: dua `BuyItem` konkuren saat saldo hanya cukup untuk 1 item hanya berhasil tepat sekali (`BEGIN IMMEDIATE`).
  - Uji: `PlaceItem` menolak lapisan salah (`Wall` ke `Floor`), ruangan tidak cocok (`kitchen` item ke `bedroom`), dan item yang belum dimiliki; berhasil saat cocok dan mengganti item sebelumnya di slot yang sama cleanly.
  - Uji: seluruh slot di `DecorSlots` berada ketat di dalam `[8..332] × [12..90]`.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter ShopAndDecorServiceTests`  
Expected: FAIL karena kelas belum ada.

- [ ] **Step 3: Implementasikan `DecorModels.cs`, `DecorSlots.cs`, `DecorRepository.cs`, `ShopAndDecorService.cs`, dan tambah `ReasonShopPurchase` pada `CoinLedgerRepository.cs`**
  - Gunakan kolom tabel `shop_catalog`, `inventory_items`, `placed_items` persis sesuai `HouseDatabase.cs`.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter ShopAndDecorServiceTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Domain/DecorModels.cs src/CozyHouse.Core/Decor src/CozyHouse.Core/Persistence/DecorRepository.cs src/CozyHouse.Core/Persistence/CoinLedgerRepository.cs tests/CozyHouse.Core.Tests/Decor/ShopAndDecorServiceTests.cs
git commit -m "feat: add decor models, room slots, catalog seed, and atomic shop service"
```

---

### Task 2: Custom Character Manifest (`character.json`), Validator & Pack Scanner

**Files:**
- Create: `src/CozyHouse.Core/Domain/CharacterPackModels.cs`
- Create: `src/CozyHouse.Core/Characters/CharacterPackValidator.cs`
- Create: `src/CozyHouse.Core/Characters/CharacterPackScanner.cs`
- Test: `tests/CozyHouse.Core.Tests/Characters/CharacterPackValidatorTests.cs`

**Interfaces:**
- Consumes: `CharacterFsmState`, `System.Text.Json`
- Produces:
  - `sealed record CharacterPersonaDef(string SystemPrompt, string Greeting)`
  - `sealed record CharacterProceduralMotionDef(bool BreathingEnabled, float BreathingAmplitude, float WalkTiltDegrees, float SquashStretchStrength)`
  - `sealed record CharacterAnimationDef(string File, int Frames, float Fps, bool Loop)`
  - `sealed record CharacterPackManifest(int SchemaVersion, string Id, string DisplayName, string ArtStyle, bool NearestNeighbor, string RigMode, int FrameWidth, int FrameHeight, float AnchorY, bool FacingDefaultRight, CharacterPersonaDef Persona, CharacterProceduralMotionDef ProceduralMotion, IReadOnlyDictionary<string, CharacterAnimationDef> Animations)`
  - `sealed record LoadedCharacterPackInfo(string DirectoryPath, CharacterPackManifest Manifest, IReadOnlyDictionary<string, string> ResolvedAnimationFiles, IReadOnlyList<string> Warnings)`
  - `sealed record CharacterPackScanResult(IReadOnlyList<LoadedCharacterPackInfo> Packs, IReadOnlyList<string> Errors)`
  - `static class CharacterPackValidator`:
    - `public const int MinFrameSize = 32;`
    - `public const int MaxFrameSize = 512;`
    - `public const string StarterCharacterId = "starter";`
    - `public static (bool IsSuccess, LoadedCharacterPackInfo? Pack, string? ErrorMessage) ValidatePackDirectory(string packDirectory)` (cek `character.json` valid, `id` sesuai `^[a-z0-9-]+$`, `frame_width`/`frame_height` `32..512`, setiap nama file di `animations` aman tanpa traversal/`..` atau path absolut, `idle.png` wajib ada dan dimensi header PNG valid `>= frame_width * frames` & `>= frame_height`; animasi opsional yang kosong/hilang/dimensinya tidak cocok otomatis *fallback* ke `idle.png` dan tercatat di `Warnings`).
    - `public static bool TryReadPngDimensions(string filePath, out int width, out int height)` (baca 24 byte header PNG IHDR langsung tanpa memuat seluruh gambar ke RAM!).
  - `static class CharacterPackScanner`:
    - `public static string GetDefaultCharactersDirectory()` (`%AppData%\CozyTaskbarHouse\data\characters`)
    - `public static CharacterPackScanResult ScanDirectory(string charactersRoot)` (membuat direktori bila belum ada, memindai subdirektori secara aman sambil melewati *reparse point*).

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.Core.Tests/Characters/CharacterPackValidatorTests.cs`**
  - Uji: paket valid hanya dengan `character.json` + `idle.png` valid lolos validasi dan otomatis memetakan `walk`/`study`/`cook`/`eat`/`sleep`/`talk` ke `idle.png` dengan `Warnings` yang jelas.
  - Uji: `id = "../evil"`, `id = "Raiden_Mei!"`, `file = "../outside.png"`, `frame_width = 16`, `frame_height = 1024`, JSON rusak, dan `idle.png` hilang semuanya ditolak dengan pesan error Indonesia.
  - Uji: `idle.png` berdimensi terlalu kecil untuk `frame_width * frames` ditolak cleanly; animasi opsional dengan dimensi salah otomatis jatuh kembali ke `idle.png` dengan warning.
  - Uji: `CharacterPackScanner.ScanDirectory` mengembalikan paket valid sekaligus daftar error untuk folder rusak tanpa crash.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter CharacterPackValidatorTests`  
Expected: FAIL karena kelas belum ada.

- [ ] **Step 3: Implementasikan `CharacterPackModels.cs`, `CharacterPackValidator.cs`, dan `CharacterPackScanner.cs`**
  - Baca header PNG 24 byte (`89 50 4E 47 0D 0A 1A 0A` + `IHDR` big-endian `width`/`height`) untuk validasi super cepat dan hemat memori.

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.Core.Tests/CozyHouse.Core.Tests.csproj --filter CharacterPackValidatorTests`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.Core/Domain/CharacterPackModels.cs src/CozyHouse.Core/Characters tests/CozyHouse.Core.Tests/Characters/CharacterPackValidatorTests.cs
git commit -m "feat: add character.json manifest validator and pack scanner"
```

---

### Task 3: `ActiveCharacterSpriteSet`, `PlaceholderDecorRenderer` & `HouseSceneRenderer` Integration

**Files:**
- Create: `src/CozyHouse.App/Rendering/ActiveCharacterSpriteSet.cs`
- Create: `src/CozyHouse.App/Rendering/PlaceholderDecorRenderer.cs`
- Modify: `src/CozyHouse.App/Rendering/HouseSceneRenderer.cs`
- Test: `tests/CozyHouse.App.Tests/Rendering/CustomCharacterAndDecorRenderTests.cs`

**Interfaces:**
- Consumes: `LoadedCharacterPackInfo`, `PlacedItem`, `DecorLayer`, `CharacterFsmState`, `ProceduralPose`, `MasterPalette`, `SkiaSharp`
- Produces:
  - `sealed class ActiveCharacterSpriteSet : IDisposable`:
    - `public static ActiveCharacterSpriteSet? Load(LoadedCharacterPackInfo pack, out string? errorMessage)` (memuat PNG unik saja! Jika `walk`/`study` fallback ke `idle.png`, hanya 1 `SKBitmap` `idle.png` yang dialokasikan dan dibagi pakai untuk menghemat RAM!).
    - `public CharacterPackManifest Manifest { get; }`
    - `public void DrawFrame(SKCanvas canvas, SKPaint paint, float posX, int floorY, CharacterFsmState state, ProceduralPose pose, double animTimeSeconds)` (memakai `SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None)` saat `NearestNeighbor == true`, mendukung *horizontal flip* sesuai `facingRight` dan `FacingDefaultRight`, serta *anchor* kaki pada `floorY`).
  - `static class PlaceholderDecorRenderer`:
    - `public static void DrawPlacedDecor(SKCanvas canvas, SKPaint paint, PlacedItem item, DecorSlot slot)` (gambar 12 item `sprite_key` memakai `MasterPalette` dan garis tepi 1 px `#1E1310`, ketat di dalam `slot.Bounds`).
  - `HouseSceneRenderer.RenderFrame(HouseStateEngine engine, string? speechBubbleText = null, IReadOnlyList<PlacedItem>? placedItems = null, ActiveCharacterSpriteSet? customCharacter = null, double animTimeSeconds = 0)` (tetap kompatibel dengan pemanggilan lama 1–2 argumen!).

- [ ] **Step 1: Tulis failing test di `tests/CozyHouse.App.Tests/Rendering/CustomCharacterAndDecorRenderTests.cs`**
  - Uji: semua 12 item dekorasi dari `DecorRepository` yang dipasang di slot valid seluruh 4 ruangan tetap menjaga margin *click-through* (`x < 8`, `x >= 332`, `y < 12`) bernilai `alpha == 0` dan lantai `(170, 95)` tetap `alpha == 255`.
  - Uji: memasang dekorasi mengubah piksel di dalam `slot.Bounds` dibanding ruangan kosong.
  - Uji: `ActiveCharacterSpriteSet.Load` pada paket 1 file (`idle.png` dipakai sebagai fallback semua animasi) hanya menyimpan 1 bitmap unik, merender frame non-transparan ke kanvas saat `RenderFrame` dipanggil, dan `Dispose()` aman dipanggil berulang kali.

- [ ] **Step 2: Jalankan test untuk memastikan gagal**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj --filter CustomCharacterAndDecorRenderTests`  
Expected: FAIL karena kelas/parameter belum ada.

- [ ] **Step 3: Implementasikan `ActiveCharacterSpriteSet.cs`, `PlaceholderDecorRenderer.cs`, dan perbarui `HouseSceneRenderer.cs`**
  - Urutan lapisan render: `HouseShell` -> `Backdrop` -> `Wall` decor -> `FurnitureHotspots` -> `Floor` decor -> `Tabletop` decor -> `Character` (custom atau placeholder) -> `Particles` -> `SpeechBubble`.
  - Di `HouseSceneRenderer`, jaga alokasi nol per frame pada jalur steady-state (gunakan ulang `_fillPaint` dan `SKBitmap` unik yang sudah dimuat).

- [ ] **Step 4: Jalankan test untuk memastikan lulus**

Run: `dotnet test tests/CozyHouse.App.Tests/CozyHouse.App.Tests.csproj`  
Expected: PASS (seluruh test lama dan baru lulus).

- [ ] **Step 5: Commit**

```bash
git add src/CozyHouse.App/Rendering/ActiveCharacterSpriteSet.cs src/CozyHouse.App/Rendering/PlaceholderDecorRenderer.cs src/CozyHouse.App/Rendering/HouseSceneRenderer.cs tests/CozyHouse.App.Tests/Rendering/CustomCharacterAndDecorRenderTests.cs
git commit -m "feat: render placed decorations and custom character sprite sets"
```

---

### Task 4: `ShopAndDecorWindow` (Tab Shop & Tab Dekor)

**Files:**
- Create: `src/CozyHouse.App/Decor/ShopAndDecorWindow.xaml`
- Create: `src/CozyHouse.App/Decor/ShopAndDecorWindow.xaml.cs`

**Interfaces:**
- Consumes: `CozyToolTheme.xaml`, `ShopAndDecorService`, `DecorRepository`, `DecorSlots`, `RoomId`
- Produces:
  - `class ShopAndDecorWindow : Window`:
    - Constructor: `(ShopAndDecorService shopService, DecorRepository decorRepo, RoomId initialRoom, Action<RoomId> onRoomDecorChanged)`
    - Public method: `public void SelectTab(string tabName)` (`"shop"` atau `"decor"`)
    - Ukuran `680 × 520` (`MinWidth="540"`, `MinHeight="420"`), `ShowInTaskbar="True"`, `WindowStartupLocation="CenterScreen"`.
    - Header: saldo koin aktual (`💰 X koin`) + tombol refresh.
    - Tab **Shop**: filter ruangan (`Semua`, `Dapur`, `Ruang Utama`, `Kamar`, `Taman`) & lapisan (`Semua`, `Dinding`, `Lantai`, `Atas Meja`), daftar kartu katalog dengan label lapisan/ruangan, harga koin, jumlah dimiliki, dan tombol **Beli** (nonaktif bila saldo `< harga`).
    - Tab **Dekor**: pemilih ruangan aktif, daftar slot ruangan tersebut (`Dinding`, `Lantai`, `Atas Meja`), item yang sedang terpasang, dropdown item kompatibel dari inventaris + `(Kosong)`, tombol **Pasang** dan **Lepas**, memanggil `onRoomDecorChanged(roomId)` agar rumah di *overlay* langsung berubah saat itu juga!

- [ ] **Step 1: Buat `ShopAndDecorWindow.xaml` dan `ShopAndDecorWindow.xaml.cs`**
  - Merge `CozyToolTheme.xaml`; nol shader/blur berat.

- [ ] **Step 2: Verifikasi build Debug & Release**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug --nologo; dotnet build CozyTaskbarHouse.sln -c Release --nologo`  
Expected: 0 warnings, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/CozyHouse.App/Decor/ShopAndDecorWindow.xaml src/CozyHouse.App/Decor/ShopAndDecorWindow.xaml.cs
git commit -m "feat: add ShopAndDecorWindow for buying and placing room decorations"
```

---

### Task 5: Character Picker in `SettingsWindow` & Full M4 Wiring in `OverlayWindow` + `App.xaml.cs`

**Files:**
- Modify: `src/CozyHouse.App/Settings/SettingsWindow.xaml`
- Modify: `src/CozyHouse.App/Settings/SettingsWindow.xaml.cs`
- Modify: `src/CozyHouse.App/Overlay/OverlayWindow.xaml.cs`
- Modify: `src/CozyHouse.App/App.xaml.cs`

**Interfaces:**
- Consumes: `CharacterPackScanner`, `LoadedCharacterPackInfo`, `ActiveCharacterSpriteSet`, `DecorRepository`, `ShopAndDecorService`, `ShopAndDecorWindow`
- Produces:
  - Bagian **Karakter Custom** di `SettingsWindow`: dropdown karakter (`Starter (Bawaan)` + paket valid hasil `CharacterPackScanner.ScanDirectory`), tombol **Refresh**, tombol **Buka Folder**, tombol **Pakai Karakter** (memanggil callback `onCharacterSelected(characterId)`), tombol **Pakai Persona ke AI** (mengisi field `Nama`, `Sapaan`, dan `System Prompt` dari `manifest.Persona`), serta tampilan peringatan/error bila ada folder paket yang sebagian fallback atau rusak.
  - `OverlayWindow` menyimpan cache ringan `_placedItemsByRoom` (diperbarui lewat `RefreshRoomDecor(RoomId)`), memegang `_activeSpriteSet` tunggal (men-`Dispose()` set lama saat berganti via `SetActiveCharacterSpriteSet(ActiveCharacterSpriteSet?)`), meneruskan `placedItems`, `_activeSpriteSet`, dan `_animTimeSeconds` ke `_renderer.RenderFrame(...)`, serta menghubungkan `ShopButton` -> `ToolRequested("shop")` dan `DecorButton` -> `ToolRequested("decor")`.
  - `App.xaml.cs` men-`seed` katalog dekorasi saat startup (`decorRepo.SeedDefaultCatalog()`), memuat karakter aktif tersimpan (fallback ke `"starter"` bila folder hilang/rusak), membuka `ShopAndDecorWindow` lewat `ToolWindowManager`, dan men-`Dispose()` `_activeSpriteSet` secara aman di `DisposeResources()`.

- [ ] **Step 1: Perbarui `SettingsWindow.xaml(.cs)`, `OverlayWindow.xaml.cs`, dan `App.xaml.cs`**
  - Jaga kompatibilitas bersih constructor `SettingsWindow` dan pastikan `_activeSpriteSet` tidak pernah double-disposed atau bocor saat startup gagal/ganti karakter/keluar.

- [ ] **Step 2: Jalankan build Debug & seluruh test suite Release**

Run: `dotnet build CozyTaskbarHouse.sln -c Debug --nologo; dotnet test CozyTaskbarHouse.sln -c Release --nologo`  
Expected: 0 warnings, 0 errors, seluruh test `CozyHouse.Core.Tests` dan `CozyHouse.App.Tests` PASS.

- [ ] **Step 3: Commit**

```bash
git add src/CozyHouse.App/Settings/SettingsWindow.xaml src/CozyHouse.App/Settings/SettingsWindow.xaml.cs src/CozyHouse.App/Overlay/OverlayWindow.xaml.cs src/CozyHouse.App/App.xaml.cs
git commit -m "feat: wire shop, decor rendering, and custom character selection"
```

---

### Task 6: Anti-Slop `pixel-normalize` Helper Script & Custom Character Guide

**Files:**
- Create: `tools/pixel-normalize/pixel_normalize.py`
- Create: `docs/custom-character-guide.md`

**Interfaces:**
- Consumes: Python + Pillow (`PIL 13.0.0`, sudah terpasang di mesin lokal) dan tepat 36 warna hex dari `MasterPalette.cs`.
- Produces:
  - `tools/pixel-normalize/pixel_normalize.py`: CLI ringan dengan argumen `--input`, `--output`, `--width`, `--height` (opsional; mendukung `--frames N` + `--frame-size WxH` untuk *sprite sheet* horizontal), `--alpha-threshold` (default `128`), `--outline` (opsional, menggambar *outline* 1 px `#1E1310` di tepi piksel buram), dan `--no-quantize` (opsional). Menggunakan *downscale* `Image.NEAREST` atau `Image.BOX`, membersihkan alpha ke `0`/`255`, memetakan setiap piksel buram ke warna terdekat di 36 warna `MasterPalette` (`#1E1310` outline), dan mencetak ringkasan validasi.
  - `docs/custom-character-guide.md`: panduan ringkas berbahasa Indonesia (taat aturan `avoid-ai-writing`: tanpa em dash, tanpa double hyphen di luar blok kode, tanpa klise) berisi struktur folder `%AppData%\CozyTaskbarHouse\data\characters\raiden-mei\`, templat `character.json` siap isi, serta contoh perintah `pixel_normalize.py`.

- [ ] **Step 1: Buat `tools/pixel-normalize/pixel_normalize.py` dan `docs/custom-character-guide.md`**
  - Salin tepat 36 nilai RGB dari `src/CozyHouse.App/Rendering/MasterPalette.cs` ke konstanta `MASTER_PALETTE` di script.

- [ ] **Step 2: Uji `pixel_normalize.py` memakai gambar uji sintetis sementara**
  - Buat PNG uji `256 × 256` RGBA dengan gradien warna acak dan tepi semi-transparan di `%TEMP%`, jalankan `python tools/pixel-normalize/pixel_normalize.py --input ... --output ... --width 64 --height 64 --outline`, lalu verifikasi via Python bahwa output berukuran `64 × 64`, seluruh nilai `alpha` hanya `0` atau `255`, dan seluruh warna piksel buram ada di `MASTER_PALETTE`. Hapus file sementara setelah uji.

- [ ] **Step 3: Commit**

```bash
git add tools/pixel-normalize/pixel_normalize.py docs/custom-character-guide.md
git commit -m "feat: add anti-slop pixel-normalize script and custom character guide"
```

---

### Task 7: Final M4 Build, Publish Check & Live RAM Audit

**Files:** *(tidak ada file produk baru; verifikasi & audit)*

- [ ] **Step 1: Jalankan seluruh test `Release` dan uji *framework-dependent publish* `win-x64`**

Run: `dotnet test CozyTaskbarHouse.sln -c Release --nologo`  
Run: `dotnet publish src/CozyHouse.App/CozyHouse.App.csproj -c Release -r win-x64 --no-self-contained -o "$env:TEMP\cozyhouse-m4-pub"` (lalu hapus folder temp setelah memeriksa ukuran paket).

- [ ] **Step 2: Audit RAM *idle* jangka panjang (60 detik) pada build `Release`**
  - Jalankan `CozyHouse.App.exe` build `Release`, pantau `Private Working Set` (Task Manager), `PrivateMemorySize64`, dan `Total WorkingSet64` pada detik ke-10, ke-30, dan ke-60 untuk memastikan tidak ada kebocoran memori (*steady/flat*) dan tetap di bawah gerbang `<= 65 MB` *Private Working Set*.

- [ ] **Step 3: Siapkan laporan akhir Fase 1 (M1–M4) & daftar uji manual**
  - Cantumkan perintah menjalankan aplikasi, ukuran hasil *publish* `win-x64`, hasil RAM 10s/30s/60s, dan checklist uji manual Shop, Dekor, ganti karakter custom, serta `pixel_normalize.py`.

---

## Self-Review

1. **Cakupan spesifikasi M4:** Seluruh lingkup M4 Bagian 11 spesifikasi tercakup (`ShopAndDecorWindow`, mode **Dekor** slot/layer `wall`/`floor`/`tabletop`, `CharacterPackValidator` + `CharacterPackScanner` + `ActiveCharacterSpriteSet` dengan validasi `character.json`, skrip bantu `pixel-normalize`, panduan karakter custom siap Raiden Mei, dan audit RAM/publish Fase 1).
2. **Kesesuaian skema M1:** Memakai `shop_catalog`, `inventory_items`, `placed_items`, `coin_ledger`, dan `settings` tanpa mengubah kolom SQLite.
3. **Konsistensi nama & tipe:** `DecorLayer`, `ShopItem`, `InventoryItem`, `PlacedItem`, `DecorSlot`, `DecorSlots`, `DecorRepository`, `ShopAndDecorService`, `CharacterPackManifest`, `LoadedCharacterPackInfo`, `CharacterPackValidator`, `CharacterPackScanner`, `ActiveCharacterSpriteSet`, `PlaceholderDecorRenderer`, dan `ShopAndDecorWindow` konsisten di seluruh task.
4. **Review Focus:** Kelima kasus tepi (atomisitas & saldo kurang Shop, validasi lapisan/ruangan/kepemilikan Dekor, keamanan `character.json`/traversal/fallback parsial, dispose bitmap & margin transparan dekorasi, dan verifikasi kuantisasi/binary-alpha `pixel_normalize.py`) semuanya memiliki test langsung.
5. **Proporsi:** Rencana fokus pada kontrak, signature, dan assertions pengujian tanpa menyalin implementasi penuh.
