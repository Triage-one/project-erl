# rFChallenge 99-02 (Friends Pack v2.1.0.2)

rFactor tabanlı **rFChallenge 1999-2002** arkadaş paketi, özel HUD ve Launcher içeren tek parça (LFS'siz) Private Git reposudur.

## Kurulum (İlk Sefer)

```bash
git clone --depth 1 https://github.com/OmerFaruk15356/rFChallenge99-02-Friends.git
```

> Not: `--depth 1` yalnızca güncel sürümü indirir ve ilk indirmeyi hızlandırır.

1. Klonlanan klasördeki `rFChallenge99-02/Rf1Launcher.exe` dosyasını çalıştırın (`.NET` veya `Python` kurulumu gerekmez).
2. İlk açılışta **Ayarlar → rF Config.exe Çalıştır** ile ekran çözünürlüğünüzü seçin.
3. **Ayarlar → Sürücü Profili Oluşturucu** üzerinden kendi sürücü profilinizi oluşturun (veya mevcut `.plr` profilinizi içe aktarın).
4. Sunucuya katılmak için üstteki **Hızlı Bağlan** kutusuna IP adresini yazıp **KATIL** butonuna basın.

## Güncelleme Alma

Yeni bir güncelleme geldiğinde klasör içinde sadece şu komutu çalıştırmanız yeterlidir:

```bash
git pull
```

Kişisel ayarlarınız (`LauncherData`, `UserData/LOG`, `ReplayFridge/Replays`, `*.log`, `*.dxvk-cache`) `.gitignore` ile hariç tutulduğundan `git pull` sırasında çakışma yaşanmaz.

## Geliştirme Notları

* Detaylı yağmur / geliştirme notları için [RAIN_DEV_NOTES.md](RAIN_DEV_NOTES.md) dosyasına bakın.
* GitHub'ın tekil dosya limiti **100 MB**'dır. Yeni eklenecek tekil binary dosyaların (`Rf1Launcher.exe`, `.mas` vb.) 100 MB'ı aşmamasına dikkat edin.
