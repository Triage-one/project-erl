# rFChallenge 99-02 — Project ERL (`v4.0.1`)

rFactor tabanlı **rFChallenge 1999-2002** arkadaş paketi ve **RF1 Launcher** kaynak kodlarını tek çatı altında tutan depo (`Triage-one/project-erl`).

## Depo Yapısı

```text
project-erl/
├── launcher/        # RF1 Launcher kaynak kodları (.NET 8 / WPF), testler ve release araçları
└── oyun/            # Hazır oyun klasörü (Rf1Launcher.exe + rFChallenge99-02_v2/rFactor + manifest)
```

- **`launcher/`**: `Rf1Launcher.sln`, `src/` (`Rf1Launcher.Core`, `Rf1Launcher.UI`, `Rf1Launcher.AdminCli`, `Rf1Launcher.ReleasePublisher`, `Rf1Launcher.CompanionApi`), `tests/`, `tools/` ve geliştirme/yayın rehberleri.
- **`oyun/`**: Oyuncuların doğrudan çalıştıracağı derlenmiş `Rf1Launcher.exe`, `rFChallenge99-02_v2/rFactor` oyun dosyaları, HUD ve Ed25519 imzalı `manifest.json` / `manifest.sig`.

---

## Oyuncular İçin Kurulum (İlk Sefer)

```bash
git clone --depth 1 https://github.com/Triage-one/project-erl.git
```

> Not: `--depth 1` yalnızca güncel sürümü indirir ve ilk indirmeyi hızlandırır.

1. Klonlanan klasördeki `oyun/Rf1Launcher.exe` dosyasını çalıştırın (`.NET` veya `Python` kurulumu gerekmez).
2. Launcher açıldığında `Triage-one/project-erl` GitHub Releases üzerinden sürüm ve dosya bütünlüğü kontrolünü otomatik yapar.
3. İlk açılışta **Ayarlar → rF Config.exe Çalıştır** ile ekran çözünürlüğünüzü seçin.
4. **Ayarlar → Sürücü Profili Oluşturucu** üzerinden kendi sürücü profilinizi oluşturun (veya mevcut `.plr` profilinizi içe aktarın).
5. Sunucuya katılmak için üstteki **Hızlı Bağlan** kutusuna IP adresini yazıp **KATIL** butonuna basın.

## Güncelleme Alma

Yeni bir güncelleme yayınlandığında launcher açılışta otomatik olarak tespit edip yalnızca değişen dosyaları indirir; ayrıca git üzerinden de güncelleyebilirsiniz:

```bash
git pull
```

Kişisel ayarlarınız (`oyun/LauncherData`, `oyun/rFChallenge99-02_v2/rFactor/Config.ini`, `UserData/LOG`, `ReplayFridge/Replays`, `*.log`, `*.dxvk-cache`) `.gitignore` ile hariç tutulduğundan çakışma yaşanmaz.

---

## Geliştirme ve Release Notları

- Launcher geliştirme ve yayınlama adımları için [launcher/UPDATE_GUIDE.md](launcher/UPDATE_GUIDE.md) ve [launcher/RELEASE_GUIDE.md](launcher/RELEASE_GUIDE.md) dosyalarına bakın.
- Yağmur / spray geliştirme notları için [RAIN_DEV_NOTES.md](RAIN_DEV_NOTES.md) dosyasına bakın.
- **Güvenlik:** Ed25519 imzalama anahtarları (`admin-keys/`, `*.key`, `*private*.json`) `.gitignore` ile engellenmiştir; asla repoya eklemeyin.
- **GitHub Limiti:** Tekil dosya limiti **100 MB**'dır (`oyun/Rf1Launcher.exe`, `.mas` vb. dosyaların 100 MB'ı aşmamasına dikkat edin).
