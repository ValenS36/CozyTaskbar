# CozyHouse Social Server

Server Minimal API ASP.NET Core 9 dengan SQLite WAL untuk fitur kunjungan teman (Fase 2, opt-in) pada Cozy Taskbar House.

Dirancang ringan untuk VPS Ubuntu 24.04 dengan 2 vCPU dan 5.4 GiB RAM. Total batas memori default container API dan Caddy sekitar 768 MiB sehingga aman berdampingan dengan layanan lain.

## Fitur Keamanan dan Privasi

- Autentikasi bearer token yang disimpan hanya dalam bentuk hash SHA-256 di SQLite.
- Persetujuan timbal balik: hanya teman berstatus `Accepted` yang dapat membaca snapshot ruangan atau mengirim kunjungan.
- Validasi ketat `item_id` dan `slot_id` dari allowlist katalog bawaan.
- Tanpa unggahan biner: hanya `application/json` dengan batas body global 16 KB, batas snapshot ruangan 8 KB, dan catatan kunjungan teks polos maksimal 60 karakter.
- Dukungan `ETag` dan `If-None-Match` (`304 Not Modified`) pada `GET /api/rooms/{friendCode}`.
- Pembatasan laju permintaan bawaan ASP.NET Core (`FixedWindowLimiter`).

## Deployment dengan Docker Compose (Disarankan)

1. Arahkan DNS record `A` domain Anda (contoh: `social.example.com`) ke IP publik VPS.
2. Buka port TCP `80` dan `443` pada firewall (`ufw allow 80/tcp; ufw allow 443/tcp`).
3. Edit `Caddyfile` dan ganti `social.example.com` dengan domain Anda.
4. Jalankan server dari direktori `server/CozyHouse.SocialServer`:

```bash
docker compose up -d --build
```

5. Periksa status layanan:

```bash
docker compose ps
curl -sS https://social.example.com/health
```

## Deployment Native dengan systemd

Gunakan cara ini bila tidak memakai Docker di Ubuntu 24.04:

1. Instal `aspnetcore-runtime-9.0` (dan `caddy` untuk HTTPS otomatis).
2. Publish binary dari mesin build:

```bash
dotnet publish server/CozyHouse.SocialServer/CozyHouse.SocialServer.csproj -c Release -o ./publish
```

3. Salin hasil `./publish` ke `/opt/cozyhouse-social`, buat user sistem dan folder data:

```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin cozyhouse
sudo mkdir -p /var/lib/cozyhouse-social
sudo chown -R cozyhouse:cozyhouse /var/lib/cozyhouse-social /opt/cozyhouse-social
```

4. Pasang unit service:

```bash
sudo cp server/CozyHouse.SocialServer/cozyhouse-social.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now cozyhouse-social
```

5. Konfigurasi Caddy di host agar memproxy domain HTTPS Anda ke `127.0.0.1:8088`.

## Backup Database SQLite

Karena mode WAL aktif, gunakan perintah `.backup` SQLite atau salin saat layanan dihentikan:

```bash
docker compose exec social-server sqlite3 /data/social.db ".backup '/data/backup.db'"
```

Atau hentikan layanan sebentar lalu salin file `/var/lib/cozyhouse-social/social.db`.

## Menghubungkan dari Aplikasi Desktop

1. Buka jendela Teman di Cozy Taskbar House.
2. Aktifkan centang mode online (opt-in).
3. Isi URL server HTTPS Anda (contoh: `https://social.example.com`).
4. Isi handle Anda lalu klik Daftar / Perbarui Profil untuk mendapatkan kode teman.
5. Token autentikasi disimpan terenkripsi menggunakan Windows DPAPI pada file terpisah (`social_token.bin`), terpisah dari API key AI.
