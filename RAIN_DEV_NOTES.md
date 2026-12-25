# Rain & Spray Geliştirme Notları

## Aktif Oyun Klasörü
- **Çalışan oyun klasörü:** `C:\Users\omerf\Downloads\rFChallenge99-02_Friends_v2.1.0.2\rFChallenge99-02\rFChallenge99-02_v2\rFactor`
- Dikkat: `v2.1.0` klasörü eski kopya; değişiklikler **`v2.1.0.2`** içinde yapılmalı.

## Hot-Reload Test Sonuçları (Doğrulandı)
- **Oyun kapatmaya gerek yok!**
- `.tdf` dosyalarındaki `Reaction=spray` değişiklikleri:
  - **Seans içinde** (garaj / Restart Session / Restart Weekend) **etki etmiyor**.
  - **Ana menüye çıkıp pisti yeniden yükleyince** (oyunu kapatmadan) **anında etki ediyor**.
- Spray'i tamamen kapatmak için `Max=0` yerine satırı `//Reaction=spray ...` şeklinde yorum satırına almak gerekiyor.

## Spray Dosya Yapısı
- **Texture:** `rFactor\GameData\Locations\F1C_RAINSPRAY.TGA` (ayrıca `ModData\F1_Challenge\Vehicles\RAINSPRAY.TGA` mevcut)
- **Genel TDF:** `rFactor\GameData\Locations\terrain.tdf`
- **Pist Bazlı TDF:** Her pistin kendi `.tdf` dosyası var ve kendi `.gdb` dosyasından (`TerrainDataFile = ...`) yükleniyor.
  - Test pisti: `rFactor\GameData\Locations\2001_Barcelona\2001_Barcelona_B\2001_Barcelona_B.tdf`
  - Geliştirme bittiğinde seçilen nihai spray ayarları tüm pist `.tdf` dosyalarına ve `terrain.tdf`'ye topluca uygulanmalı.

## Mevcut Spray Parametreleri (Başlangıç / İyi Durum)
```ini
Reaction=spray Tex=F1C_RAINSPRAY.TGA Max=6144 Pixel=NoReduceDetail Scale=(1.5,.7,2.6) Growth=(2.4,1.15,3.2) GrowthVel=(.068,.055,.36) Power=.16 RampSpeed=48 OffsetVel=.1 ASDEnvelope=(.35,1.15,2.3) DestBlend=InvSrcAlpha SrcBlend=SrcAlpha
```

### Parametre Özeti
- `Scale=(x,y,z)`: Başlangıç boyutu
- `Growth=(x,y,z)`: Başlangıçtan bitişe büyüme miktarı
- `GrowthVel=(x,y,z)`: Hıza bağlı ekstra büyüme
- `Power`: Büyüme eğrisi
- `RampSpeed`: Bu hızın altında spray şeffaflığı azalır
- `OffsetVel`: Araca göre hız yönünde başlangıç ofseti
- `ASDEnvelope=(Attack, Sustain, Decay)`: Partikül yaşam süresi / solma zarfı

## Durum
- `2001_Barcelona_B.tdf` test sonrası orijinal haline geri alındı (spray açık).
- Sonraki adım: `2001_Barcelona_B.tdf` üzerinde hızlı iterasyonla (ana menüden pist reload ederek) mevcut spray'i daha da geliştirmek, ardından tüm pistlere yaymak.
