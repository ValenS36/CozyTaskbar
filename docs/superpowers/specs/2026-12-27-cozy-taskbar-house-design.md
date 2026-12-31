# Dokumen Desain: Cozy Taskbar House

**Tanggal:** 27 Desember 2026  
**Status:** Implemented (Fase 1 / M1-M4)  
**Platform target:** Windows 10/11 (Fase 1)  
**Stack utama:** C# / .NET 9, WPF, SkiaSharp 2D, SQLite  

Dokumen ini merangkum keputusan yang sudah disepakati bersama pengguna sekaligus menandai bagian yang masih berupa `(usulan desain)` agar mudah dikoreksi sebelum masuk ke tahap rencana implementasi.

---

## 1. Ringkasan, Tujuan, dan Motivasi

Cozy Taskbar House adalah aplikasi pendamping desktop (*desktop companion*) sekaligus game santai 2D tampilan horizontal untuk Windows dengan gaya **warm cozy pixel art** (nuansa kayu gelap hangat, pencahayaan kuning lembut, garis tepi 1 px cokelat gelap yang tegas pada furnitur depan dan karakter chibi). Konsep utamanya adalah sebuah rumah mungil tanpa bingkai yang secara bawaan duduk tepat di atas taskbar dengan kanvas virtual `340 × 110 px` (skala *integer* bawaan `2x` = `680 × 220 px`, dapat dipilih `1x`, `2x`, atau `3x`) dan dapat digeser bebas ke posisi mana saja di layar seperti *Taskbar Hero*. Area kosong di luar gambar rumah dan tombol UI dibuat tembus klik (*click-through*) sehingga tidak mengganggu aplikasi lain yang sedang dipakai.

Di dalam rumah tinggal satu karakter yang dapat bergerak bebas, berpindah ruangan sendiri, dan berinteraksi dengan furnitur (memasak, makan, belajar, tidur). Karakter ini juga terhubung dengan Cloud AI (memakai API key milik pengguna sendiri) untuk mengobrol sehari-hari serta membuatkan *task* beserta hadiah koinnya. Koin dipakai membeli dekorasi di *shop* untuk memperindah ruangan.

Motivasi utama proyek ini adalah menjadi **teman belajar dan ruang produktivitas pribadi** harian. Furnitur rumah langsung berfungsi sebagai pintu masuk ke alat produktivitas: mengklik lemari buku di kamar membuka koleksi buku lokal, mengklik meja belajar atau papan catatan membuka *notes*, dan fitur timer fokus (Pomodoro serta teknik belajar lain) mengajak karakter ikut menemani sesi belajar. Format karakter dibuat terbuka agar pengguna dapat memasang karakter sendiri, misalnya Raiden Mei dari *Honkai Impact 3rd*.

---

## 2. Tujuan, Batasan Ruang Lingkup, dan Anti-Tujuan

### Tujuan (Goals)
- **Hemat RAM dan ringan:** Aplikasi berjalan terus di latar depan dengan target pemakaian RAM sekitar 35–65 MB saat diam (*idle*) dan 55–90 MB saat jendela pop-up aktif.
- **Animasi 2D yang terasa luwes tanpa Live2D:** Menggunakan *sprite sheet* PNG yang dipadukan dengan gerak prosedural ringan (napas pelan, efek *squash and stretch*, kedipan, partikel ikon emosi).
- **Furnitur fungsional (*diegetic UI*):** Objek rumah (lemari buku, meja belajar, jam/timer, karakter) langsung membuka fitur terkait saat diklik.
- **Pendamping belajar & AI:** Timer Pomodoro/teknik belajar lain, catatan Markdown lokal, rak buku file lokal dengan pelacak progres, obrolan AI, dan pembuatan *task* berhadiah koin lewat Cloud API pengguna.
- **Format custom karakter terbuka:** Satu folder karakter (`character.json` + PNG) yang mudah diisi ulang, termasuk untuk karakter Raiden Mei milik pengguna.
- **Siap untuk fase online:** Lapisan data dan arsitektur dirancang modular melalui antarmuka layanan sehingga fitur *friendlist*, kunjungan rumah teman, dan karakter mampir dapat ditambahkan di Fase 2 tanpa membongkar inti simulasi.

### Batasan Ruang Lingkup (Non-Goals Fase 1)
- Pembaca PDF/EPUB bawaan di dalam aplikasi (file buku dibuka memakai aplikasi pembaca bawaan Windows).
- Menjalankan model AI lokal (LLM) di dalam paket aplikasi.
- Dukungan Live2D Cubism SDK pada versi awal.
- Porting ke macOS atau Linux pada Fase 1.
- Server multiplayer *real-time* dan sinkronisasi online pada Fase 1 (hanya disiapkan antarmuka dan format *snapshot* datanya).

### Anti-Tujuan (Anti-Goals)
- Penggunaan RAM *idle* melampaui 120 MB (dianggap gagal terhadap syarat ringan).
- Area transparan di luar gambar rumah yang menghalangi klik pengguna pada jendela di belakangnya.
- Membakar kuota token AI untuk gerak jalan, pindah ruangan, atau aksi harian otonom karakter.
- Mengunci daftar karakter sehingga pengguna tidak bisa menambah aset sendiri.
- Menyertakan aset berhak cipta pihak ketiga (seperti sprite resmi Raiden Mei) di dalam repositori proyek. Proyek menyertakan satu karakter placeholder orisinal; pengguna meletakkan aset Raiden Mei pribadi ke folder `characters/`.

---

## 3. Kendala Utama dan Anggaran Sumber Daya

### Anggaran RAM dan Performa (usulan desain)

| Kondisi Aplikasi | Target RAM | Strategi Teknis |
|---|---|---|
| Rumah *overlay* diam (*idle*) | 35–65 MB | Hanya tekstur ruangan aktif dan *sprite sheet* karakter aktif yang berada di memori; *frame rate* turun ke 15–20 FPS saat tidak ada interaksi aktif. |
| Rumah aktif + 1 pop-up terbuka | 55–90 MB | Jendela pop-up (Notes, Buku, Chat, Shop, Pomodoro) dibuat *on-demand* saat dibuka, lalu di-*dispose* dan cache teksturnya dibersihkan saat ditutup. |
| Mode tersembunyi / diminimalkan | < 40 MB | *Render loop* SkiaSharp dijeda penuh; timer Pomodoro tetap berjalan memakai perhitungan selisih waktu (*timestamp delta*) yang hampir nol beban CPU. |
| Ukuran file aset *sprite* | <= 20 MB per karakter | Atlas PNG dioptimalkan resolusinya (lebar frame disarankan 128–256 px untuk chibi atau 48–96 px untuk *pixel art*) agar tidak memakan memori bitmap berlebihan. |

### Ketahanan Offline dan Keamanan
- **Operasional offline penuh:** Simulasi rumah, gerak dan aksi otonom karakter, timer belajar, *notes*, koleksi buku, *shop*, serta penataan dekorasi tetap berjalan normal tanpa koneksi internet. Koneksi internet hanya dibutuhkan saat memanggil API AI (dan fitur online pada Fase 2).
- **Penyimpanan API key:** API key Cloud AI tidak pernah ditulis sebagai teks biasa di file konfigurasi atau database. Kunci dienkripsi secara lokal menggunakan Windows DPAPI (`System.Security.Cryptography.ProtectedData`, lingkup `CurrentUser`) *(usulan desain)*.

### Lingkungan Lokal Terverifikasi
Saat pemeriksaan mesin pengembangan tanggal 27 Desember 2026:
- Terpasang: **.NET SDK 9.0.301**, **Node.js v24.11.1**, **Python (Miniconda)**, **Git**.
- Belum terpasang: **Rust / Cargo**, **Godot 4**.

---

## 4. Pemilihan Pendekatan dan Teknologi

Dua opsi populer disingkirkan sejak awal: **Electron** (memakan sekitar 250–500 MB RAM karena menjalankan Chromium penuh) dan **Unity/Unreal** (terlalu berat untuk pendamping taskbar yang aktif berjam-jam).

Berikut perbandingan empat pendekatan yang masih masuk akal:

| Pendekatan | Perkiraan RAM | Kelebihan | Kekurangan | Status |
|---|---|---|---|---|
| **C# / .NET 9 (WPF + SkiaSharp 2D + SQLite)** | 35–75 MB | Transparansi per piksel dan *click-through* native Windows berjalan stabil; fitur geser jendela (`DragMove`) mulus; pop-up produktivitas mudah dibuat ringan dan langsung melepas memori saat ditutup; `.NET 9.0.301` sudah terpasang di PC pengguna; siap untuk HTTP/WebSocket di Fase 2. | Fokus khusus Windows pada Fase 1; tata letak UI memakai XAML. | **Dipilih** |
| **Rust Native (`eframe`/`egui` + `wgpu` + Win32)** | 15–45 MB | Pemakaian RAM paling kecil dan ukuran biner akhir sangat ringkas. | Toolchain Rust dan MSVC C++ Build Tools belum terpasang; *click-through* transparan Windows perlu kode Win32 manual; styling UI produktivitas hangat (*cozy*) di `egui` memakan waktu lebih lama. | Ditolak |
| **Godot 4** | 50–90 MB | Editor 2D kuat dan sudah memiliki `Skeleton2D` bawaan untuk rig tulang 2D di masa depan. | Belum terpasang; kurang nyaman untuk membangun UI aplikasi produktivitas seperti editor Markdown, daftar buku, dan panel obrolan AI panjang. | Ditolak |
| **Tauri v2 (Rust + WebView2)** | 90–160 MB | UI modern cepat dibangun memakai HTML/CSS. | RAM paling besar karena proses browser WebView2 tetap berjalan; Rust belum terpasang; pengaturan *click-through* transparan per piksel di Windows lebih rumit. | Ditolak |

**Alasan keputusan:** Pengguna meminta teknologi mutakhir sekaligus paling optimal di antara opsi yang dibahas. Kombinasi **C# / .NET 9 + WPF + SkiaSharp 2D + SQLite** dipilih karena memenuhi anggaran RAM rendah, menangani *overlay* transparan Windows tanpa trik rapuh, mempercepat pembuatan panel produktivitas yang nyaman dipakai, serta langsung siap dijalankan di lingkungan lokal tanpa instalasi *engine* tambahan.

*(Catatan usulan desain: untuk pemetaan file `character.json` dan komunikasi HTTP AI dipakai `System.Text.Json` serta `HttpClient` bawaan .NET 9; untuk database lokal dipakai `Microsoft.Data.Sqlite` agar dependensi seminimal mungkin.)*

---

## 5. Arsitektur Sistem

Arsitektur memisahkan antarmuka *overlay*, inti simulasi 2D, layanan produktivitas/AI, dan lapisan penyimpanan agar Fase 2 online cukup menambahkan implementasi baru pada kontrak `ISocialSyncService`.

```mermaid
flowchart TD
    subgraph UI["Presentation Layer (WPF + SkiaSharp)"]
        OV["OverlayWindow (Transparan, Click-Through, Draggable)"]
        SK["SkiaSharp 2D Canvas (Ruangan, Furnitur, Karakter)"]
        POP["ToolPopups (Dibuka On-Demand)"]
        P_POM["FocusAndTasksWindow (Timer + Daftar Task)"]
        P_NOTE["NotesWindow"]
        P_BOOK["BookshelfWindow"]
        P_CHAT["AiChatWindow"]
        P_SHOP["ShopAndDecorWindow"]
        P_SET["SettingsWindow"]
        P_FR["FriendsWindow (Fase 2)"]
        OV --> SK
        OV -.-> POP
        POP --- P_POM
        POP --- P_NOTE
        POP --- P_BOOK
        POP --- P_CHAT
        POP --- P_SHOP
        POP --- P_SET
        POP --- P_FR
    end

    subgraph CORE["Simulation Core"]
        ENG["HouseStateEngine"]
        FSM["CharacterBehaviorFSM (Otonom Lokal)"]
        ANIM["ProceduralAnimator (Napas, Squash/Stretch, Partikel)"]
        ECON["EconomyAndTaskService (Koin, Reward Clamp)"]
        CLDR["CustomCharacterLoader (Validasi + Fallback)"]
        ENG --> FSM
        ENG --> ANIM
        ENG --> CLDR
        ENG --> ECON
    end

    subgraph SVC["Productivity & AI Services"]
        STUDY["StudyTimerService"]
        NOTES["NotesService (Markdown)"]
        BOOK["BookshelfService (Process.Start)"]
        AI["AiClientService (Cloud API Adapter)"]
        SYNC["ISocialSyncService (Stub Fase 1 / HTTP-WS Fase 2)"]
    end

    subgraph DATA["Persistence Layer (Lokal)"]
        DB["SQLite (cozyhouse.db)"]
        FS_CH["Folder characters/ (PNG + character.json)"]
        FS_NT["Folder notes/ (.md) & covers/"]
        DPAPI["Windows DPAPI Key Store (API Key)"]
    end

    SK --> ENG
    P_POM --> STUDY
    P_POM --> ECON
    STUDY --> FSM
    P_NOTE --> NOTES
    P_BOOK --> BOOK
    P_CHAT --> AI
    AI --> ECON
    P_SHOP --> ECON
    P_SET --> AI
    P_SET --> CLDR
    P_FR --> SYNC

    ENG --> DB
    ECON --> DB
    STUDY --> DB
    NOTES --> DB
    NOTES --> FS_NT
    BOOK --> DB
    BOOK --> FS_NT
    CLDR --> FS_CH
    AI --> DPAPI
    SYNC --> DB
```

**Penjelasan alur tanggung jawab:**
- `OverlayWindow` menjadi satu-satunya jendela yang selalu aktif. Jendela pop-up di `ToolPopups` tidak pernah disimpan di memori saat tertutup.
- `CharacterBehaviorFSM` berjalan lokal tanpa memanggil AI. Saat `StudyTimerService` aktif dalam mode fokus, status karakter ikut berpindah ke `study` di dekat meja belajar.
- `CustomCharacterLoader` membaca folder `characters/`, memastikan tekstur hanya dimuat untuk karakter yang sedang dipakai, dan otomatis mengganti animasi yang belum tersedia dengan `idle.png`.

---

## 6. Sketsa Tampilan dan Interaksi Jendela

Berikut sketsa tata letak *overlay* rumah di atas taskbar Windows (contoh saat tab ruangan **Kamar** aktif). Kanvas virtual *pixel art* berukuran **340 × 110 px** (rasio sekitar 3:1) dirender memakai *nearest-neighbor integer scaling* dengan pilihan **`1x` (`340 × 110 px`)**, **`2x` bawaan (`680 × 220 px`)**, dan **`3x` (`1020 × 330 px`)** agar bentuk piksel tetap tajam dan tidak pecah (*tanpa mixels*) *(usulan desain)*. Bar navigasi bawah memakai 4 tab teks untuk ruangan serta tombol ikon ringkas ber-*tooltip* untuk aksi supaya tetap muat rapi.

```text
  (Area transparan di sekitar rumah = tembus klik ke desktop/aplikasi lain)

        +------------------------------------------------------------------+
        |  [Jendela]        [Papan Notes]        +-------------------+     |
        |   ~~~~~           +---------+          |   Lemari Buku     |     |
        |   ~ * ~           | === === |          | [|][|][|] [|][|]  |     |
        |                   +---------+          | [|][|]   [|][|][|]|     |
        |                   +-----------+        +-------------------+     |
        |    +-------+      | Meja Bljr |   .-"-.   (Sedang fokus!)        |
        |    | Kasur |      |  [Laptop] |  ( o.o )                         |
        |    +-------+      +-----------+   /| |\                          |
        |  ==============================================================  |
        |  [Dapur][Ruang Utama][Kamar*][Taman] | [Fokus][Chat][Shop][Dekor]|
        |                                      | [Set][Geser][Sembunyikan] |
        +------------------------------------------------------------------+
  ==========================================================================
  [Start] [Taskbar Windows ...]                                 [Jam][Tray]
```

### Pemetaan Klik Furnitur (*Diegetic Mapping*)

| Objek / Tombol yang Diklik | Jendela / Respons yang Muncul |
|---|---|
| **Lemari Buku** (Kamar) | Membuka `BookshelfWindow` (daftar file buku lokal, sampul, filter, progres baca, buka file di pembaca Windows). |
| **Meja Belajar / Papan Notes** (Kamar / Ruang Utama) | Membuka `NotesWindow` (catatan Markdown lokal, tag/folder, pencarian). |
| **Karakter** | Memunculkan gelembung bicara pendek di atas kepala; klik ganda atau klik tombol **Chat** membuka `AiChatWindow`. |
| **Kasur / Kompor / Meja Makan / Tanaman** | Memicu reaksi animasi lokal karakter atau membuka status aksi saat itu *(usulan desain)*. |
| **Tombol Fokus & Task / Jam Dinding** | Membuka `FocusAndTasksWindow` (dua tab: timer belajar + daftar *task* harian dari AI maupun manual). |
| **Tombol Shop / Dekor** | Membuka `ShopAndDecorWindow` untuk membeli item atau masuk ke mode tata letak furnitur di ruangan aktif. |
| **Tombol Geser (Handle) / Area Kosong Bingkai** | Menggeser posisi jendela *overlay* bebas di layar Windows (`DragMove`); posisi terakhir disimpan otomatis. |
| **Tombol Sembunyikan** | Melipat rumah ke ikon *System Tray* dan menjeda *render loop* SkiaSharp agar beban CPU/GPU mendekati nol. |

*(Catatan usulan desain: tombol `[Fokus]`, `[Chat]`, `[Shop]`, `[Dekor]`, `[Set]`, `[Geser]`, dan `[Sembunyikan]` ditampilkan sebagai ikon ringkas dengan tooltip; `[Shop]` dan `[Dekor]` juga bisa disatukan dalam menu panel `ShopAndDecorWindow` agar bar bawah tetap lega.)*

---

## 7. Alur Pengguna Utama (User Flows)

### 7.1 Siklus Task AI, Koin, Shop, dan Dekorasi

```mermaid
flowchart LR
    A["User tekan mode 'Buat Task' di Chat AI"] --> B["AiClientService kirim konteks + persona"]
    B --> C["AI balas JSON task + saran koin"]
    C --> D["EconomyAndTaskService validasi & batasi koin (10-100)"]
    D --> E["Kartu pratinjau tampil untuk dikonfirmasi user"]
    E --> F["User simpan -> masuk tab Tasks di FocusAndTasksWindow"]
    F --> G["User centang selesai -> koin bertambah + reaksi karakter"]
    G --> H["User beli dekorasi di Shop"]
    H --> I["Masuk mode Dekor: pasang di slot ruangan"]
    I --> J["Tersimpan di SQLite placed_items"]
```

### 7.2 Interaksi Furnitur Produktivitas dan Sesi Belajar

```mermaid
flowchart TD
    A["User klik objek di rumah"] --> B{"Objek apa?"}
    B -->|"Lemari Buku"| C["Buka BookshelfWindow"]
    C --> C1["Tambah/pilih buku lokal"]
    C1 --> C2["Process.Start buka di pembaca Windows"]
    C1 --> C3["Catat progres halaman / status baca"]
    B -->|"Meja / Papan Notes"| D["Buka NotesWindow"]
    D --> D1["Buat / edit / cari catatan Markdown"]
    B -->|"Jam / Tombol Fokus"| E["Buka FocusAndTasksWindow (tab Fokus)"]
    E --> E1["Pilih teknik (25/5, 52/17, 50/10, Flowtime)"]
    E1 --> E2["Karakter pindah ke Kamar & jalankan animasi study"]
    E2 --> E3["Sesi selesai -> bonus koin kecil + notif lembut"]
```

### 7.3 Memasang Karakter Custom (contoh: Raiden Mei)

```mermaid
flowchart LR
    A["Siapkan folder characters/raiden-mei/"] --> B["Isi character.json + idle.png (+ opsional aksi lain)"]
    B --> C["Klik Refresh di Settings -> Karakter"]
    C --> D["CustomCharacterLoader validasi JSON & dimensi frame"]
    D --> E{"Valid?"}
    E -->|"Ya"| F["Karakter muncul di daftar & langsung dipakai"]
    E -->|"Sebagian animasi kosong"| G["Fallback otomatis ke idle.png + info peringatan"]
    E -->|"JSON/idle.png rusak"| H["Tolak muat, tetap pakai karakter sebelumnya + pesan error jelas"]
```

### 7.4 Kunjungan Rumah Teman (Fase 2 Online)

```mermaid
sequenceDiagram
    participant U as User (Aplikasi Lokal)
    participant API as Backend Online (Fase 2)
    participant F as Data Rumah Teman

    U->>API: Tambah teman via Friend Code / lihat Friendlist
    API-->>U: Daftar teman + status kunjungan
    U->>API: Pilih "Kunjungi Rumah" atau "Kirim Karakter Mampir"
    API->>F: Ambil room snapshot (layout dekorasi + metadata karakter)
    F-->>API: Snapshot JSON ringan (tanpa file gambar berat)
    API-->>U: Snapshot ruangan & id karakter tamu
    U->>U: Render rumah teman (pakai sprite lokal jika ada, fallback ke avatar standar jika tidak)
```

---

## 8. Rincian Fitur dan Keputusan Desain

Setiap bagian memisahkan **Keputusan Pengguna** dari **Usulan Desain** agar jelas mana yang sudah dikunci dan mana yang masih dapat diubah.

### 8.1 Empat Ruangan dan Gerak Otonom Karakter
- **Keputusan Pengguna:** Rumah 2D horizontal terbagi per ruangan lewat tombol navigasi (Dapur, Ruang Utama/Tamu, Kamar, Taman). Karakter bergerak bebas, berpindah ruangan sendiri, dan melakukan aktivitas (memasak, makan, belajar, tidur).
- **Usulan Desain:**
  - *State machine* lokal (`CharacterBehaviorFSM`) memiliki status `Idle`, `Walk`, `Cook`, `Eat`, `Study`, `Sleep`, `TendGarden`, dan `Talk`.
  - Karakter memilih jadwal aktivitas ringan berdasarkan waktu lokal Windows (misalnya lebih sering `Sleep` larut malam atau `Cook` di jam makan), namun tetap bisa berubah acak saat *idle* agar tidak terasa kaku.
  - Saat user sedang membuka ruangan A dan karakter pindah sendiri ke ruangan B, ikon kecil muncul di tombol tab ruangan B sebagai penanda lokasi karakter.
  - Jika user mengaktifkan timer fokus, jadwal otonom ditangguhkan sementara agar karakter menemani di posisi meja belajar.

### 8.2 Animasi Luwes, Gaya Pixel Art, dan Pipeline Aset AI Anti-Slop
- **Keputusan Pengguna:** Gaya visual rumah, furnitur, dan karakter adalah **warm cozy pixel art** (mengacu pada referensi kafe *pixel art* yang diunggah pengguna: palet kayu hangat gelap, lampu kuning lembut, garis tepi 1 px cokelat tua `#1E1310` yang konsisten, karakter chibi mungil). Fase awal memakai format *sprite sheet* 2D agar RAM ringan, dengan gerak prosedural agar terasa luwes. Aset akhir direncanakan dibuat memakai AI dengan alur kendali kualitas agar hasilnya tidak terlihat seperti *AI slop*.
- **Usulan Desain (Animasi & Aset Awal):**
  - Seluruh gambar pada kanvas `340 × 110 px` dirender dengan filter *nearest-neighbor* (`SKSamplingOptions` / `SKFilterMode.Nearest`) pada skala bilangan bulat (`1x`, `2x`, `3x`).
  - `ProceduralAnimator` menambahkan gerak napas sinus halus (geser Y 1 piksel virtual), pantulan *squash and stretch* ringan saat mulai/berhenti aksi atau diklik, sedikit kemiringan saat berjalan (*tilt* ±3 derajat), serta partikel kecil bergaya piksel/vektor SkiaSharp (`Zzz`, uap panci, ikon hati/tanda tanya, kilau fokus).
  - Untuk M1 dan M2, aplikasi memakai aset *pixel art* placeholder bawaan buatan kode/palet agar fungsionalitas utama dapat langsung diuji sembari pengguna menyiapkan aset final.
  - Skema `character.json` menyediakan bidang `rig_mode` (`"sprite_sheet"` saat ini, disiapkan ruang untuk `"layered_chibi"` pada pembaruan mendatang jika pengguna ingin karakter dengan potongan kepala, rambut, dan tangan terpisah).
- **Pipeline Aset AI Anti-Slop *(usulan desain)*:**
  1. **Satu *Master Palette* bersama:** Seluruh ruangan, furnitur, dan karakter mengacu pada satu palet terbatas berisi 32–48 warna hangat (termasuk warna garis tepi tunggal `#1E1310`). Keseragaman warna adalah pembeda terbesar antara *pixel art* yang rapi dan hasil AI mentah.
  2. **Grid piksel tetap:** Karakter memakai frame `48 × 48` atau `64 × 64 px`; furnitur dan dekorasi mengikuti kelipatan `16 px` sehingga tidak ada ukuran piksel yang campur aduk (*mixels*).
  3. **Skrip normalisasi otomatis (`pixel-normalize`):** Skrip lokal ringan untuk membersihkan hasil mentah AI sebelum masuk aplikasi: *downscale* paksa ke grid virtual, hapus *alpha* setengah transparan agar tepi tidak buram (*binary alpha*), petakan seluruh warna ke *Master Palette* (*quantization*), dan cek konsistensi garis tepi 1 px.
  4. **Pisahkan generasi per lapisan:** Latar ruangan kosong, tiap objek furnitur/dekorasi, dan sprite karakter dibuat terpisah agar objek dapat diklik (*hit-test*), diganti di mode Dekor, dan tidak ada artefak menyatu antara karakter dan meja.
  5. **Sedikit *keyframe* bersih:** Gunakan 2–4 *keyframe* konsisten per aksi (misalnya `idle` dan `walk`), lalu serahkan keluwesan gerak ke `ProceduralAnimator` agar bentuk wajah dan aksesori karakter tidak berubah-ubah antar frame. Sentuhan akhir manual sekitar 5 menit pada mata, garis tepi, dan teks kecil (seperti papan nama) di LibreSprite/Aseprite jauh meningkatkan kualitas akhir.

### 8.3 Pendamping Belajar (Pomodoro dan Teknik Lain)
- **Keputusan Pengguna:** Ada fitur Pomodoro serta teknik belajar lain yang menyatu dengan kehadiran karakter di rumah.
- **Usulan Desain:**
  - Preset bawaan: **Pomodoro** (25 menit fokus / 5 istirahat), **52/17** (52 fokus / 17 istirahat), **Deep Work** (50 fokus / 10 istirahat), dan **Flowtime** (stopwatch naik, durasi istirahat proporsional 1/5 waktu fokus).
  - Menyelesaikan satu blok fokus memberi bonus koin kecil (misalnya 1 koin per 5 menit fokus, dibulatkan ke bawah) dan mencatat durasi ke tabel `study_sessions`.
  - Notifikasi akhir sesi berupa gelembung dialog karakter dan suara lembut opsional yang dapat dimatikan.

### 8.4 Adaptor Cloud AI dan Sistem Task + Koin
- **Keputusan Pengguna:** Menggunakan API AI milik pengguna (Cloud API, tanpa model lokal). Karakter dapat diajak mengobrol sehari-hari serta membuatkan *task* beserta hadiah koinnya.
- **Usulan Desain:**
  - Adaptor `AiClientService` mendukung dua profil protokol umum lewat pengaturan URL endpoint, nama model, dan API key: **OpenAI-compatible** (`/v1/chat/completions`, mencakup OpenAI, Groq, OpenRouter, DeepSeek, dan penyedia serupa) serta **Gemini API**.
  - **Pemicu pembuatan task:** Di dalam `AiChatWindow` disediakan tombol mode eksplisit **"Buat Task"** yang terpisah dari obrolan biasa *(usulan desain)*. Pendekatan ini lebih stabil di berbagai penyedia API OpenAI-compatible maupun Gemini dibanding deteksi otomatis di chat biasa, serta mencegah teks JSON mentah bocor ke gelembung obrolan.
  - Saat mode **"Buat Task"** dipakai, aplikasi meminta keluaran JSON terstruktur berisi `title`, `description`, `category`, `difficulty`, dan `suggested_coins`, lalu menampilkannya sebagai **kartu pratinjau** yang dapat disetujui atau dibatalkan pengguna sebelum disimpan ke daftar *task* *(usulan desain)*.
  - **Penjaga ekonomi koin:** Nilai koin dari AI selalu divalidasi dan dibatasi (`clamp`) di sisi lokal antara **10–100 koin per task** (menurut tingkat kesulitan) dengan batas maksimum klaim harian (misalnya **500 koin/hari** dari *task* AI) agar progres dekorasi tetap seru dan tidak langsung habis dalam satu prompt.
  - **Aturan koin task manual (Keputusan Pengguna):** *task* yang dibuat manual sendiri bernilai **0 koin** agar ekonomi koin tetap terikat pada *task* dari AI dan sesi belajar fokus.
  - Riwayat obrolan yang dikirim ke AI dibatasi (misalnya 12 pesan terakhir) plus ringkasan konteks waktu, ruangan aktif, dan *persona* karakter agar hemat token dan responsif.
  - Kegagalan jaringan atau *rate limit* menampilkan pesan error ramah tanpa membekukan simulasi rumah.

### 8.5 Sistem Shop dan Penataan Dekorasi
- **Keputusan Pengguna:** Dekorasi dibeli memakai koin di *shop* agar tampilan rumah tiap pengguna berbeda.
- **Usulan Desain:**
  - Katalog awal mencakup item dasar untuk keempat ruangan (lampu gantung, lukisan dinding, karpet, tanaman pot, mug meja, bantal, rak mini, hiasan taman).
  - Penempatan dekorasi menggunakan **sistem slot dan lapisan (*layer*)** per ruangan: `wall` (dinding), `floor` (lantai), dan `tabletop` (di atas meja/lemari). Setiap slot memiliki batas posisi valid agar item menempel rapi, tidak melayang aneh, dan tidak menutupi tombol navigasi maupun jalur jalan karakter.
  - Saat masuk mode **Dekor**, item yang dimiliki dapat dipasang, dipindah antar slot yang cocok, atau dikembalikan ke inventaris.

### 8.6 Notes dan Koleksi Buku
- **Keputusan Pengguna:** *Notes* ringan dibuka dari furnitur terkait; koleksi buku berupa file lokal + pelacak progres yang dibuka lewat aplikasi pembaca bawaan Windows (Opsi 1).
- **Usulan Desain:**
  - **Notes:** Setiap catatan disimpan sebagai file `.md` biasa di folder `data/notes/` dan diindeks di SQLite (judul, tag, folder, tanggal ubah) agar pencarian cepat dan file tetap mudah di-backup manual oleh pengguna. Editor di `NotesWindow` berupa teks polos Markdown yang ringan dengan opsi pratinjau sederhana berbasis WPF `FlowDocument` (tanpa WebView2). Jika pengguna mengedit file `.md` di luar aplikasi (misalnya lewat VS Code), indeks SQLite diperbarui saat jendela dibuka atau lewat tombol **Sinkronisasi** manual *(usulan desain)*.
  - **Koleksi Buku:** Menyimpan jalur file lokal (PDF, EPUB, dokumen lain) atau tautan URL, sampul opsional (`data/covers/`), penulis, kategori, status (`Ingin Dibaca`, `Sedang Dibaca`, `Selesai`), halaman saat ini, dan total halaman. Sampul dipilih manual oleh pengguna (otomatis diperkecil menjadi thumbnail tinggi maks 240 px) dengan sampul generik bawaan jika kosong, sehingga aplikasi tidak perlu menyertakan pustaka parser PDF/EPUB berat *(usulan desain)*. Jika file lokal sudah dipindah/dihapus, aplikasi menampilkan penanda file hilang serta tombol untuk menautkan ulang lokasinya.

### 8.7 Kesiapan Fase 2 Online
- **Keputusan Pengguna:** Konten online masuk fase lanjutan (*friendlist*, mengunjungi rumah teman, karakter bisa mampir ke rumah teman).
- **Usulan Desain:**
  - Fase 1 menyiapkan kontrak `ISocialSyncService` (dengan implementasi `OfflineSocialSyncService` lokal) dan serialisasi *room snapshot* JSON ringan (hanya ID ruangan, ID item dekorasi, posisi slot, nama/ID karakter).
  - Jika pengguna mengunjungi rumah teman yang memakai paket karakter *custom* yang tidak ada di PC lokal, aplikasi otomatis menampilkan avatar tamu bawaan dengan label nama karakter tersebut. File gambar karakter tidak diunggah paksa ke server demi keamanan hak cipta dan penghematan bandwidth.

---

## 9. Spesifikasi Paket Karakter Custom (`character.json`)

Setiap karakter custom berada di satu folder tersendiri:

```text
data/characters/<character-id>/
  character.json      (wajib)
  idle.png            (wajib - sprite sheet horizontal atau 1 frame statis)
  walk.png            (opsional)
  cook.png            (opsional)
  eat.png             (opsional)
  study.png           (opsional)
  sleep.png           (opsional)
  talk.png            (opsional)
```

Jika file aksi opsional tidak ada, `CustomCharacterLoader` otomatis memakai `idle.png` sebagai cadangan agar karakter tetap dapat langsung dijalankan saat aset masih dicicil.

### Contoh Templat `character.json`

Contoh berikut menggunakan nama folder generik; pengguna dapat menggantinya dengan data karakter pribadi seperti Raiden Mei:

```json
{
  "schema_version": 1,
  "id": "custom-character-template",
  "display_name": "Nama Karakter",
  "art_style": "pixel_art",
  "nearest_neighbor": true,
  "rig_mode": "sprite_sheet",
  "frame_width": 64,
  "frame_height": 64,
  "anchor_y": 0.96,
  "facing_default": "right",
  "persona": {
    "system_prompt": "Tulis kepribadian, gaya bicara, dan sifat karakter di sini.",
    "greeting": "Selamat datang kembali. Mau fokus belajar atau istirahat sebentar?"
  },
  "procedural_motion": {
    "breathing_enabled": true,
    "breathing_amplitude": 0.02,
    "walk_tilt_degrees": 3.0,
    "squash_stretch_strength": 0.08
  },
  "animations": {
    "idle":  { "file": "idle.png",  "frames": 4, "fps": 6,  "loop": true },
    "walk":  { "file": "walk.png",  "frames": 6, "fps": 10, "loop": true },
    "study": { "file": "study.png", "frames": 4, "fps": 6,  "loop": true },
    "cook":  { "file": "cook.png",  "frames": 4, "fps": 8,  "loop": true },
    "eat":   { "file": "eat.png",   "frames": 4, "fps": 6,  "loop": true },
    "sleep": { "file": "sleep.png", "frames": 2, "fps": 3,  "loop": true },
    "talk":  { "file": "talk.png",  "frames": 4, "fps": 8,  "loop": true }
  }
}
```

Aturan validasi loader *(usulan desain)*:
- `id` hanya boleh berisi huruf kecil, angka, dan tanda hubung (`a-z`, `0-9`, `-`).
- `frame_width` dan `frame_height` harus berada di antara 32 dan 512 px agar konsumsi RAM bitmap tetap terkendali.
- Dimensi PNG harus merupakan kelipatan wajar dari `frame_width` dan `frames`.

---

## 10. Skema Data Lokal (SQLite + Folder Lokal)

Database disimpan di `%AppData%\CozyTaskbarHouse\data\cozyhouse.db` *(usulan desain)* agar aman dari masalah izin tulis di folder instalasi. API key disimpan terpisah dalam bentuk terenkripsi DPAPI.

| Tabel | Kolom Utama | Fungsi |
|---|---|---|
| `settings` | `key`, `value` | Posisi X/Y jendela *overlay*, skala tampilan, karakter aktif, ruangan awal, preset endpoint/model AI (tanpa API key teks biasa). |
| `rooms` | `id`, `name`, `theme_id`, `sort_order` | Definisi 4 ruangan (`kitchen`, `living`, `bedroom`, `garden`). |
| `shop_catalog` | `item_id`, `name`, `room_scope`, `layer`, `price_coins`, `sprite_key`, `is_default` | Katalog seluruh furnitur dan dekorasi. |
| `inventory_items` | `item_id`, `quantity`, `acquired_at` | Item yang sudah dimiliki pengguna. |
| `placed_items` | `id`, `room_id`, `item_id`, `slot_id`, `layer`, `pos_x`, `pos_y`, `z_index` | Tata letak dekorasi aktif di setiap ruangan. |
| `character_state` | `id`, `active_character_id`, `current_room_id`, `fsm_state`, `pos_x`, `updated_at` | Posisi terakhir dan status karakter saat aplikasi ditutup. |
| `tasks` | `id`, `title`, `description`, `category`, `difficulty`, `coin_reward`, `status`, `source`, `created_at`, `completed_at` | Daftar *task* dari AI maupun manual beserta status klaim koinnya. |
| `coin_ledger` | `id`, `delta`, `reason`, `ref_id`, `created_at` | Catatan mutasi koin (audit saldo dan batas klaim harian *task* AI). |
| `study_sessions` | `id`, `technique`, `planned_minutes`, `actual_minutes`, `coins_earned`, `started_at`, `ended_at` | Riwayat sesi belajar Pomodoro dan teknik lain. |
| `notes` | `id`, `title`, `folder`, `tags_json`, `file_path`, `updated_at` | Indeks metadata catatan yang isi lengkapnya berada di file `.md`. |
| `books` | `id`, `title`, `author`, `category`, `target_path`, `is_url`, `cover_path`, `status`, `current_page`, `total_pages`, `updated_at` | Data koleksi buku lokal beserta progres baca. |
| `chat_messages` | `id`, `character_id`, `role`, `content`, `created_at` | Riwayat obrolan pengguna dengan karakter (dipangkas saat dikirim sebagai konteks ke API). |

---

## 11. Tahapan Pengembangan dan Titik Review

Setiap milestone diakhiri dengan **titik review bersama pengguna** (demo hasil jalan, pengecekan alur, dan pengukuran RAM aktual di Task Manager Windows) sebelum lanjut ke milestone berikutnya.

| Milestone | Ruang Lingkup | Kriteria Selesai | Titik Review Pengguna |
|---|---|---|---|
| **M1: Fondasi Rumah & Karakter Hidup** | Proyek `.NET 9 WPF + SkiaSharp`, jendela *overlay* transparan & *click-through*, geser bebas + simpan posisi, *System Tray*, 4 ruangan navigasi tombol, karakter placeholder orisinal, `CharacterBehaviorFSM`, `ProceduralAnimator`, SQLite dasar. | Jendela stabil di atas taskbar, area transparan tembus klik, karakter jalan & pindah ruangan otomatis, RAM *idle* <= 65 MB. | Review ukuran jendela, rasa gerak prosedural, tata letak 4 ruangan, dan metrik RAM awal. |
| **M2: Furnitur Produktivitas** | Klik furnitur (*hit-test*), `StudyTimerService` + `FocusAndTasksWindow` (4 teknik belajar + karakter ikut fokus + tab daftar *task*), `NotesService` + `NotesWindow` (file `.md`, pratinjau ringan, cari/tag, sinkronisasi manual), `BookshelfService` + `BookshelfWindow` (file lokal + sampul manual + progres + buka aplikasi Windows). | Seluruh furnitur interaktif berjalan offline; pop-up melepas memori saat ditutup. | Review kenyamanan alur belajar, tampilan pop-up catatan & lemari buku, serta uji memori. |
| **M3: AI Companion & Task Koin** | Enkripsi DPAPI untuk API key, `AiClientService` (OpenAI-compatible & Gemini), `AiChatWindow`, *persona* karakter, generator *task* JSON + validasi batas koin (`coin_ledger`), gelembung dialog karakter. | Chat lancar memakai API pengguna; *task* baru terbit dengan hadiah 10–100 koin; mode offline tetap stabil. | Review kualitas *prompt* kepribadian karakter, UI chat, dan keseimbangan hadiah koin. |
| **M4: Shop, Dekorasi, Custom Karakter & Audit RAM** | `ShopAndDecorWindow`, mode **Dekor** (slot/layer dinding, lantai, meja), `CustomCharacterLoader` lengkap + validasi `character.json`, skrip bantu `pixel-normalize` untuk pipeline aset AI anti-slop, panduan aset Raiden Mei, profil ulang RAM/CPU jangka panjang. | Membeli & menata dekorasi tersimpan permanen; paket karakter custom dapat dipasang tanpa ubah kode; target RAM terpenuhi pada uji 1 jam. | Review katalog dekorasi, uji pasang aset karakter custom, dan laporan akhir RAM/CPU Fase 1. |
| **M5 (Fase 2): Fitur Online** | Implementasi backend ringan untuk `ISocialSyncService`, akun sederhana & *friend code*, *friendlist*, kunjungan *room snapshot* teman, fitur karakter mampir dengan fallback avatar aman. | Dua pengguna dapat saling mengunjungi rumah dan mengirim karakter mampir dengan aman. | Review desain protokol backend, aturan privasi/keamanan, dan *user flow* sosial sebelum eksekusi M5. |

**Target distribusi Fase 1 *(usulan desain)*:** Milestone M1 sampai M4 dibangun sebagai *framework-dependent build* `win-x64` untuk pengujian lokal (menghemat ukuran file karena `.NET 9` sudah terpasang di mesin pengembangan). Opsi paket portabel *self-contained* untuk dibagikan ke teman disiapkan saat memasuki uji coba sosial pada akhir M4 atau awal M5.

---

## 12. Implemented Delta (Post-M4)

Bagian ini merangkum perubahan yang sudah diimplementasikan setelah baseline M1 sampai M4 di atas:

- **Lapisan audio, suara karakter, SFX prosedural, dan TTS dinamis:** `AudioModels.cs` mendefinisikan 23 `VoiceCueKeys` kanonis (termasuk cue Phase B `app_startup`, `app_goodbye`, `pomodoro_start`, `shop_buy`, `idle_hum`, `idle_chat`, serta cue sosial `friend_visit_in` dan `friend_visit_out`). `HouseAudioService` memutar klip suara lokal dari blok `voice` dan folder `voices/` (`.wav`/`.mp3` dengan validasi header dan varian bernomor `_1`, `_2`) serta 7 file WAV prosedural dari `ProceduralSfxGenerator` (16-bit 22050 Hz mono di `data/sfx/`). `TtsClientService` menyediakan sintesis TTS dinamis (Gemini 3.8 TTS dan endpoint HTTP kustom), Gemini Voice Design, serta cache disk terbatas di `data/audio_cache/` (maksimal 25 file).
- **Plate ruangan Opsi A (`322 × 96 px`, `FloorY = 103`):** Lima plate PNG tertanam di `src/CozyHouse.App/Assets/Rooms/` (`kitchen.png`, `kitchen_eat.png`, `living.png`, `bedroom.png`, `garden.png`) masing-masing berukuran `322 × 96 px`, digambar di dalam outline 1 px `[RoomLeftX..RoomRightX) × [RoofTopY..Height)` (`[8..332) × [12..110)`). Konstanta lantai karakter berada di `HouseStateEngine.FloorY = 103`. Karakter kustom dengan `frame_height > 32` diskalakan ke `ScaledTargetHeight = 72 px`, dan opsi `nearest_neighbor: true` menonaktifkan gerak fraksional napas/tilt/squash sambil mempertahankan *click hop* integer 1 sampai 3 px.
- **System Tray Win32 murni:** `TrayIconController` mendaftarkan ikon tray dan menu konteks memakai P/Invoke `Shell_NotifyIconW` serta `ContextMenu` WPF tanpa dependensi WinForms atau GDI+ terkelola.
- **HUD overlay terbaru:** Tombol alat (Mode Interaktif, Suara Karakter, Fokus & Tugas, Chat AI, Shop, Dekorasi, Pengaturan, Sembunyikan ke Tray) dipindah ke tombol dan popup menu hamburger kanan atas (`HamburgerButton` dan `HamburgerPopup`). Bar bawah setinggi 28 px menampilkan 4 tab ruangan di kiri serta lencana saldo koin dan jam/tanggal lokal Indonesia di kanan dengan ikon fase waktu dari `HudClockFormatter` (Pagi 05-10, Siang 11-14, Sore 15-17, Malam 18-04).
- **Penyimpanan rahasia DPAPI (`data/ai_key.bin`):** `DpapiSecretStore` mengenkripsi API key Cloud AI melalui `crypt32.dll` DPAPI lingkup `CurrentUser` di `%AppData%\CozyTaskbarHouse\data\ai_key.bin` dengan penulisan atomik via file temporer dan penghapusan buffer plaintext dari memori (`CryptographicOperations.ZeroMemory`).
