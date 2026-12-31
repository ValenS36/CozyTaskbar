# Panduan Karakter Kustom CozyTaskbarHouse

Panduan ini menjelaskan cara menyiapkan dan memasang paket karakter kustom (misalnya aset pribadi Raiden Mei) ke dalam **CozyTaskbarHouse** tanpa mengubah kode sumber proyek. Aset pihak ketiga berhak cipta tidak disimpan di repositori, jadi setiap paket kustom ditaruh langsung di folder data lokal pengguna.

## 1. Lokasi dan Struktur Folder

Simpan paket karakter di bawah `%AppData%\CozyTaskbarHouse\data\characters\`. Untuk karakter dengan ID `raiden-mei`, susun foldernya seperti berikut:

```text
%AppData%\CozyTaskbarHouse\data\characters\raiden-mei\
├── character.json
├── idle.png            (wajib)
├── walk.png            (opsional)
├── cook.png            (opsional)
├── eat.png             (opsional)
├── study.png           (opsional)
├── sleep.png           (opsional)
├── talk.png            (opsional)
├── tend_garden.png     (opsional)
└── voices\             (opsional, klip .wav atau .mp3)
    ├── greet_morning.wav
    ├── headpat_1.wav
    └── headpat_2.mp3
```

### Animasi Wajib vs Opsional (*Automatic Fallback*)

- **`idle.png` wajib ada.** Jika `character.json` tidak mencantumkan `idle`, filenya tidak ada, atau dimensi PNG lebih kecil dari `frame_width * frames` kali `frame_height`, paket karakter akan ditolak saat pemindaian.
- **Animasi opsional (`walk`, `cook`, `eat`, `study`, `sleep`, `talk`) tidak wajib dibuat semua sejak awal.** Jika entri opsional tersebut belum dicantumkan di `character.json`, file PNG belum tersedia, atau ukurannya belum memenuhi syarat, `CharacterPackValidator` otomatis memakai `idle.png` sebagai pengganti (*fallback*) sambil mencatat pesan peringatan ringan. Animasi `tend_garden` juga dapat didefinisikan di `character.json` dan akan divalidasi jika dicantumkan; jika dihilangkan, `ActiveCharacterSpriteSet` langsung memakai `idle` tanpa pesan peringatan.

## 2. Templat `character.json` Siap Pakai (Raiden Mei)

Simpan teks JSON berikut sebagai `%AppData%\CozyTaskbarHouse\data\characters\raiden-mei\character.json`, lalu sesuaikan jumlah `frames`, `fps`, dan `persona` dengan aset Anda:

```json
{
  "schema_version": 1,
  "id": "raiden-mei",
  "display_name": "Raiden Mei",
  "art_style": "pixel_art",
  "nearest_neighbor": true,
  "rig_mode": "sprite_sheet",
  "frame_width": 64,
  "frame_height": 64,
  "anchor_y": 0.96,
  "facing_default": "right",
  "persona": {
    "system_prompt": "Kamu adalah Raiden Mei yang tenang, teliti, hangat, dan sesekali mengingatkan pengguna untuk beristirahat di sela kerja.",
    "greeting": "Selamat datang kembali. Teh hangat sudah siap, mari selesaikan pekerjaan pelan-pelan."
  },
  "procedural_motion": {
    "breathing_enabled": true,
    "breathing_amplitude": 0.02,
    "walk_tilt_degrees": 3.0,
    "squash_stretch_strength": 0.08
  },
  "animations": {
    "idle": {
      "file": "idle.png",
      "frames": 4,
      "fps": 6,
      "loop": true
    },
    "walk": {
      "file": "walk.png",
      "frames": 4,
      "fps": 8,
      "loop": true
    },
    "cook": {
      "file": "cook.png",
      "frames": 4,
      "fps": 6,
      "loop": true
    },
    "eat": {
      "file": "eat.png",
      "frames": 4,
      "fps": 5,
      "loop": true
    },
    "study": {
      "file": "study.png",
      "frames": 2,
      "fps": 4,
      "loop": true
    },
    "sleep": {
      "file": "sleep.png",
      "frames": 2,
      "fps": 2,
      "loop": true
    },
    "talk": {
      "file": "talk.png",
      "frames": 4,
      "fps": 8,
      "loop": true
    }
  },
  "voice": {
    "language_code": "ja-JP",
    "gemini_voice": "Kore",
    "gemini_style": "calm, warm, gentle young Japanese female voice",
    "clips": {
      "greet_morning": "voices/greet_morning.wav",
      "headpat": [
        "voices/headpat_1.wav",
        "voices/headpat_2.mp3"
      ]
    }
  }
}
```

Jika Anda baru memiliki `idle.png` satu frame berukuran `64x64`, cukup isi `"frames": 1` pada bagian `idle` dan hapus dulu entri `walk` hingga `talk` sampai sprite lainnya siap.

## 3. Aturan Validasi Paket Karakter

Saat aplikasi memindai folder `%AppData%\CozyTaskbarHouse\data\characters\`, beberapa batas berikut diperiksa secara otomatis:

- **`id`:** hanya boleh memakai huruf kecil `a-z`, angka `0-9`, dan tanda hubung `-` (pola `^[a-z0-9-]+$`). ID `"starter"` dicadangkan untuk karakter bawaan sehingga tidak bisa dipakai ulang.
- **Ukuran frame (`frame_width` dan `frame_height`):** masing-masing harus berada di rentang `32` sampai `512` piksel. Ukuran `64x64` direkomendasikan agar detail wajah dan rambut tetap bersih saat diskalakan ke ruang rumah virtual.
- **Format JSON:** `schema_version` harus `1`, ukuran berkas maksimal 256 KB, serta tidak boleh ada komentar atau koma gantung (*trailing comma*).
- **Orientasi dan jangkar:** `facing_default` bernilai `"right"` atau `"left"`, sedangkan `anchor_y` harus lebih besar dari `0` hingga maksimal `1.5`.
- **Skala target virtual:** frame dengan `frame_height > 32` diskalakan otomatis ke tinggi target `ScaledTargetHeight = 72 px` di kanvas virtual (contoh: frame `64x64` dirender sekitar `72x72` piksel virtual).
- **Perilaku `nearest_neighbor`:** saat `nearest_neighbor: true`, renderer memakai `SKFilterMode.Nearest` tanpa mipmap, membulatkan ukuran gambar, offset, dan posisi horizontal (`posX`) ke piksel integer, serta menonaktifkan efek fraksional napas (*breathing*), kemiringan jalan (*walk tilt*), dan *squash/stretch*. Efek *click hop* tetap dipertahankan berupa lonjakan integer 1 sampai 3 piksel ke atas saat diklik atau dielus (kecuali saat tidur di ranjang). Saat `nearest_neighbor: false`, renderer memakai `SKFilterMode.Linear` dan mengaktifkan gerak prosedural fraksional.
- **Format dan ukuran *sprite sheet*:** semua gambar harus berformat PNG asli dengan lebar minimal `frame_width * frames` dan tinggi minimal `frame_height`. Saat dimuat oleh renderer, ukuran maksimal satu berkas *sprite sheet* dibatasi `4096x4096` piksel (maksimal `16.777.216` piksel).
- **Keamanan jalur file:** nama file animasi dan klip suara harus berupa jalur relatif di dalam folder paket karakter. Jalur absolut, `..`, karakter `:`, nama perangkat Windows, maupun symlink/*reparse point* akan ditolak.

## 4. Menyiapkan Aset dengan `pixel_normalize.py`

Aset beresolusi tinggi atau hasil *AI art* sering memiliki tepi semi-transparan (*alpha halo*) dan jumlah warna yang berantakan. Jalankan skrip bantu `tools/pixel-normalize/pixel_normalize.py` (membutuhkan Python dan Pillow) dari root repositori untuk merapikannya sebelum dipakai.

### Contoh 1: Sprite Tunggal `idle.png` (`64x64`) dengan Palet Rumah & Outline

```bash
python tools/pixel-normalize/pixel_normalize.py --input raw/raiden_mei_idle.png --output "%AppData%\CozyTaskbarHouse\data\characters\raiden-mei\idle.png" --width 64 --height 64 --outline
```

### Contoh 2: *Sprite Sheet* Horizontal Multi-Frame (`4` frame `64x64` = `256x64`)

```bash
python tools/pixel-normalize/pixel_normalize.py --input raw/raiden_mei_walk_strip.png --output "%AppData%\CozyTaskbarHouse\data\characters\raiden-mei\walk.png" --frames 4 --frame-size 64x64 --outline
```

Opsi `--frames` dan `--frame-size` memotong dan mengecilkan tiap frame secara terpisah sehingga warna antar frame tidak saling bocor saat memakai filter `box`, sekaligus menjaga garis tepi `--outline` tetap berada di dalam batas masing-masing frame.

### Contoh 3: Mempertahankan Warna Asli Karakter (`--no-quantize`)

Secara bawaan, skrip memetakan piksel buram ke 36 warna hangat `MasterPalette` agar menyatu dengan interior kayu kafe. Untuk karakter berpalet warna khas seperti ungu atau biru gelap pada Raiden Mei, tambahkan `--no-quantize` agar warna asli tetap terjaga sambil tetap membersihkan alpha ke `0` atau `255` dan menambahkan outline `#1E1310`:

```bash
python tools/pixel-normalize/pixel_normalize.py --input raw/raiden_mei_idle.png --output "%AppData%\CozyTaskbarHouse\data\characters\raiden-mei\idle.png" --width 64 --height 64 --no-quantize --outline
```

### Ringkasan Opsi CLI

- `--input`: jalur gambar sumber (PNG, JPG, atau WebP).
- `--output`: jalur hasil PNG.
- `--width`, `--height`: ukuran target untuk gambar satu frame.
- `--frames`, `--frame-size`: jumlah frame horizontal dan ukuran per frame (misalnya `64x64`).
- `--alpha-threshold`: batas transparansi `0` sampai `255` (bawaan `128`). Piksel di bawah batas menjadi transparan penuh (`alpha = 0`), sisanya menjadi buram penuh (`alpha = 255`).
- `--outline`: menambah garis tepi 1 piksel berwarna `#1E1310` di sekeliling piksel buram dalam batas tiap frame.
- `--no-quantize`: melewati pemetaan ke 36 warna `MasterPalette`.
- `--resample`: metode *downscale*, pilih `box` (bawaan, bersih untuk gambar resolusi tinggi) atau `nearest` (cocok jika sumber sudah berupa *pixel art* bersih).

## 5. Tips *Touch-Up* Manual 5 Menit (LibreSprite / Aseprite)

Setelah menormalisasi gambar dengan skrip, luangkan sekitar lima menit di **LibreSprite** atau **Aseprite** untuk memeriksa bagian berikut sebelum dipakai di aplikasi:

1. **Posisi telapak kaki:** pastikan kaki menyentuh posisi vertikal yang sama di tiap frame (sekitar 2 hingga 3 piksel dari tepi bawah kanvas `64x64`) supaya cocok dengan `anchor_y: 0.96` dan tidak tampak melayang di atas bayangan lantai.
2. **Piksel liar (*stray pixels*):** hapus titik 1 piksel yang tersisa di latar transparan akibat sisa *downscale*.
3. **Keterbacaan wajah dan poni:** karena karakter diskalakan ke tinggi virtual `ScaledTargetHeight = 72 px` di jendela rumah virtual, rapikan mata dan kontras rambut agar ekspresinya tetap jelas saat dirender di atas lantai ruangan.
4. **Sambungan outline `#1E1310`:** periksa tepi bahu, ujung rambut, dan lipatan baju; tambahkan atau rapikan 1 piksel outline jika ada bagian yang putus di sudut.
5. **Kesejajaran animasi:** untuk *sprite sheet* multi-frame, aktifkan *onion skin* agar tinggi kepala dan lebar bahu antar frame tetap konsisten sebelum mengekspor ulang ke format PNG.

## 6. Konfigurasi Suara & Klip Audio (`voice` dan `voices/`)

Paket karakter dapat menyertakan suara lokal (`.wav` atau `.mp3`) serta pengaturan suara TTS dinamis melalui blok opsional `voice` di `character.json`.

### Kolom Blok `voice`

- **`language_code`:** kode bahasa opsional untuk sintesis TTS Gemini (contoh: `"ja-JP"`, `"id-ID"`).
- **`gemini_voice`:** nama suara bawaan Gemini TTS (contoh: `"Kore"`) atau ID suara hasil Gemini Voice Design.
- **`gemini_style`:** arahan gaya bicara opsional untuk prompt sintesis TTS.
- **`clips`:** objek pemetaan dari *cue key* ke jalur file relatif berupa satu string (`"voices/greet_morning.wav"`) atau array string (`["voices/headpat_1.wav", "voices/headpat_2.mp3"]`). Jalur file yang mencoba keluar dari folder paket atau melewati symlink/*reparse point* menolak seluruh paket. Jika file hilang atau header audio rusak, `CharacterPackValidator` mencatat peringatan dan melewati klip tersebut.
- **`subtitles` (opsional):** objek pemetaan string dari *cue key* atau nama klip (misalnya `"greet_morning_1"`) ke teks subtitle singkat. `CharacterPackValidator` memangkas spasi berlebih, membatasi panjang maksimal 120 karakter (dengan peringatan jika dipotong), dan mencatat peringatan lalu melewati entri non-string.

### Penemuan Otomatis di Folder `voices/`

Selain entri eksplisit pada `voice.clips`, `CharacterPackValidator` otomatis memindai folder `voices/` di dalam folder paket karakter (dilewati jika folder berupa symlink/*reparse point* atau tidak dapat diakses):

- Hanya file `.wav` dan `.mp3` yang nama dasarnya (tanpa ekstensi) cocok dengan salah satu `VoiceCueKeys` yang dimuat.
- **Varian bernomor** didukung dengan akhiran `_<angka>`, misalnya `headpat_1.wav`, `headpat_2.mp3`, atau `greet_morning_02.wav`.
- Klip hasil `voice.clips` dan hasil pemindaian otomatis digabung, dideduplikasi per cue, diurutkan, lalu diputar bergiliran (*round-robin*).
- File symlink/*reparse point* di dalam `voices/` dan file di luar batas folder paket dilewati.

### Aturan Validasi File WAV dan MP3

Setiap klip audio diperiksa oleh `CharacterPackValidator.TryValidateAudioClipFile`:

- **Ekstensi:** `.wav` atau `.mp3` (tidak peka huruf besar/kecil).
- **Ukuran file:** minimal `12` byte dan maksimal `5 MB` (`5.242.880` byte).
- **Header `.wav`:** byte `0..3` harus `RIFF` dan byte `8..11` harus `WAVE`.
- **Header `.mp3`:** byte `0..2` harus `ID3`, atau dua byte pertama memiliki penanda sinkronisasi frame MPEG (`byte[0] == 0xFF` dan `(byte[1] & 0xE0) == 0xE0`).
- Klip yang gagal validasi dicatat sebagai peringatan dan dilewati tanpa menolak paket karakter.

### Daftar 23 `VoiceCueKeys` Kanonis

Berikut seluruh 23 kunci cue yang dikenali oleh `VoiceCueKeys` (termasuk cue Phase B dan kunjungan teman):

| Kategori | Cue Key |
|---|---|
| Sapaan waktu | `greet_morning`, `greet_afternoon`, `greet_evening`, `greet_night` |
| Interaksi dan aktivitas | `headpat`, `click`, `cook`, `eat`, `study`, `sleep`, `tend_garden` |
| Timer, tugas, dan toko | `pomodoro_start`, `pomodoro_done`, `break_done`, `task_reward`, `shop_buy`, `decor_placed` |
| Idle dan siklus aplikasi | `idle_hum`, `idle_chat`, `app_startup`, `app_goodbye` |
| Sosial (Fase 2) | `friend_visit_in`, `friend_visit_out` |
