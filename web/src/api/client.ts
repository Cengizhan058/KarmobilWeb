// API istemcisi. Arayüz ve API aynı adresten sunulur (geliştirmede Vite proxy'si).

const TOKEN_ANAHTARI = 'km-token'
const YONETICI_TOKEN_ANAHTARI = 'km-yonetici-token'

export type HaritaSiniri = { x1: number; y1: number; x2: number; y2: number }

export type OturumKullanici = {
  id: number
  kullaniciAdi: string
  adSoyad: string | null
  seviye: string
  firmaKodu: string | null
  aracYonetimi: boolean
  grupYonetimi: boolean
  raporlar: boolean
  cihazProgramlama: boolean
  kullaniciAyarlari: boolean
  harita: boolean
  komut: boolean
  supervisor: boolean
  altKullaniciLimiti: number
  akilliBlokaj: boolean
  haritaSiniri: HaritaSiniri | null
  tema: string | null
  /** 0 plaka, 1 cihaz ID, 2 sürücü, 3 hız (users.GORUNUM) */
  etiket: number
  araclariGrupla: boolean
  arizalilariGizle: boolean
  /** Gider takibi açık (clients.FMS = 1) aracı var mı */
  giderYonetimi: boolean
  dvrVar: boolean
  /** Yönetici paneli yetki kodları (users.ADMINRIGHTS; yalnız seviye 'a'). */
  yoneticiYetkileri: string[]
  /** Yönetici "kullanıcı olarak giriş" yaptıysa yöneticinin kullanıcı adı. */
  vekilYonetici: string | null
}

export type GorunumAyari = Partial<Pick<OturumKullanici, 'etiket' | 'araclariGrupla' | 'arizalilariGizle'>>

export type Bayi = {
  bid: string
  baslik: string | null
  logo: string | null
  destekTel: string | null
  destekWeb: string | null
}

export type AracDurumu = 'Hareketli' | 'Rolanti' | 'Park' | 'VeriYok'

export type AracKonum = {
  id: number
  cihazId: string
  plaka: string
  durum: AracDurumu
  kontak: boolean
  lat: number | null
  lon: number | null
  hiz: number
  yon: number
  gpsHatasi: boolean
  batarya: string | null
  isi: string | null
  surucu: string | null
  gpsTarihi: string | null
  sinyalTarihi: string | null
  /** Son sinyalden bu yana geçen saat; 72 ve üstü eski sitede 'arızalı' sayılır. */
  sinyalYasiSaat: number | null
  adres: string | null
  cihazTipi: string | null
  /** 0 araç, 1 kişi */
  cihazTuru: number
  grupIdleri: number[]
  dvr: boolean
  motorBlokeli: boolean
  gunlukKm: number | null
  kadranKm: number | null
  /** Araç Yönetimi'nde seçilen harita ikonu (clients.ICON; çizimler lib/aracSimgeleri.ts) */
  ikon: number
}

export type Grup = { id: number; ad: string; ustId: number | null }

export type AracDetay = {
  id: number
  cihazId: string
  plaka: string
  cihazTanimi: string
  gsm: string | null
  imei: string | null
  aracSahibi: string | null
  aracCinsi: string | null
  aracMarkasi: string | null
  aracTipi: string | null
  aciklama: string | null
  dvrAdresi: string | null
  batarya: number | null
  motorBlokaj: 'aktif' | 'pasif' | null
  azamiHiz: number | null
  bugunKm: number | null
  kontakAcik: boolean
  sonKontakKapama: string | null
  sonKontakKapamaAdresi: string | null
  parkSuresiDakika: number | null
  sonKontakAcma: string | null
  sonKontakAcmaAdresi: string | null
  kontakAcikSureDakika: number | null
  sonAlarm: string | null
  sonAlarmTarihi: string | null
  sonAlarmAdresi: string | null
  ilkSinyal: string | null
  kayitTarihi: string | null
}

export type GecmisNokta = {
  id: number
  zaman: string
  lat: number
  lon: number
  hiz: number
  yon: number
  kontak: boolean
  raporKodu: string
  durum: string
  alarm: string | null
  adres: string | null
  surucu: string | null
  isi: number | null
  kadranKm: number | null
  /** Yanlış saatli / hatalı konumlu kayıt: tabloda gösterilir, rota çizgisine girmez. */
  sapma: boolean
}

export type Duraklama = { baslangic: string; bitis: string; dakika: number; lat: number; lon: number; adres: string | null; kontak: boolean }

export type Gecmis = {
  aracId: number
  plaka: string
  baslangic: string
  bitis: string
  toplamKm: number
  azamiHiz: number
  noktalar: GecmisNokta[]
  duraklar: Duraklama[]
}

export type RaporParametre = { ad: string; baslik: string; tur: 'sayi' | 'metin' | 'secim' | 'onay'; varsayilan: string | null; secenekler: { deger: string; ad: string }[] | null; kaynak: string | null }

export type RaporTanimi = {
  kod: string
  baslik: string
  arac: 'yok' | 'tek' | 'cok'
  tarih: 'yok' | 'aralik' | 'ay'
  azamiGun: number
  /** Gider Yönetimi raporu: araçlar giderAraclari() listesinden. */
  gider: boolean
  parametreler: RaporParametre[]
}

export type RaporKolon = { ad: string; baslik: string; tur: 'metin' | 'sayi' | 'tarih' | 'sure' | 'km' | 'koordinat' }

export type RaporSonucu = {
  kod: string
  baslik: string
  kolonlar: RaporKolon[]
  satirlar: Record<string, unknown>[]
  ozet: string | null
}

export type HaritaKatmanlari = {
  bolgeler: { id: number; ad: string; renk: string; noktalar: [number, number][] }[]
  katmanlar: {
    id: number; ad: string; renk: string; ikon: string | null; boyut: number; paylasilan: boolean; paylas: boolean
    noktalar: { id: number; baslik: string; aciklama: string | null; lat: number; lon: number; cap: number | null }[]
  }[]
  rotalar: { id: number; ad: string; renk: string; noktalar: [number, number][] }[]
}

export type YonetimAraci = { id: number; cihazId: string; plaka: string; cihazTipi: string | null; ikon: number }

/** Araç yönetimi formu. Tarihler yyyy-MM-dd; motor/lastik "kaç km sonra" (boş = değiştirme). */
export type AracKaydiIstegi = {
  plaka: string; aracSahibi: string | null; aracCinsi: string | null; aracMarkasi: string | null; aracTipi: string | null
  surucu: string | null; aciklama: string | null; ikon: number
  muayene1: string | null; muayene2: string | null; sigorta1: string | null; sigorta2: string | null
  kasko1: string | null; kasko2: string | null; egzoz1: string | null; egzoz2: string | null
  muayeneUyari: boolean; sigortaUyari: boolean; kaskoUyari: boolean; egzozUyari: boolean
  kadranKm: number; motorKm: number | null; motorUyari: boolean; lastikKm: number | null; lastikUyari: boolean
}
export type AracKaydi = AracKaydiIstegi & { id: number; cihazId: string; gsm: string | null; cihazTipi: string | null; kadranTarihi: string | null }

export type YonetimGrubu = { id: number; ad: string; ustId: number | null; araclar: number[] }
export type GiderAlani = { kolon: string; baslik: string; tip: 'tarih' | 'tarihSaat' | 'metin' | 'not' | 'tamSayi' | 'sayi' | 'tutar' | 'secim'; uz: number; secenekler: string[] | null; zorunlu: boolean }
export type GiderTuru = { kod: string; baslik: string; tablo: string; alanlar: GiderAlani[] }
export type GiderKaydi = { id: number; alanlar: Record<string, string | number | null> }
export type CihazSorunu = { kod: string; seviye: 'kritik' | 'uyari' | 'bilgi'; baslik: string; ayrinti: string }
export type CihazSagligi = { toplamArac: number; araclar: { id: number; cihazId: string; plaka: string; sonSinyal: string | null; sorunlar: CihazSorunu[] }[] }
export type ArizaliArac = { id: number; cihazId: string; plaka: string; sonSinyal: string | null; ilkSinyal: string | null; cihazTipi: string | null; aciklama: string | null }

export type RfidKart = { id: number; kartNo: string; adSoyad: string | null; ehliyetNo: string | null; gsmNo: string | null; kayitTarihi: string | null }

export class ApiHatasi extends Error {
  durum: number
  kod?: string
  constructor(mesaj: string, durum: number, kod?: string) {
    super(mesaj)
    this.durum = durum
    this.kod = kod
  }
}

export const auth = {
  token: (): string | null => {
    try { return localStorage.getItem(TOKEN_ANAHTARI) } catch { return null }
  },
  isLoggedIn: (): boolean => !!auth.token(),
  kaydet: (token: string) => {
    try { localStorage.setItem(TOKEN_ANAHTARI, token) } catch { /* özel pencere vb. */ }
  },
  cikis: () => {
    try { localStorage.removeItem(TOKEN_ANAHTARI); localStorage.removeItem(YONETICI_TOKEN_ANAHTARI) } catch { /* yok say */ }
  },
  /** Kullanıcı olarak giriş: yönetici jetonu saklanır, kullanıcı jetonu etkin olur. */
  vekilGir: (token: string) => {
    try {
      const yonetici = localStorage.getItem(TOKEN_ANAHTARI)
      if (yonetici) localStorage.setItem(YONETICI_TOKEN_ANAHTARI, yonetici)
      localStorage.setItem(TOKEN_ANAHTARI, token)
    } catch { /* yok say */ }
  },
  /** Yönetici jetonuna döner; saklı jeton yoksa (süresi dolmuş vb.) false. */
  yoneticiyeDon: (): boolean => {
    try {
      const yonetici = localStorage.getItem(YONETICI_TOKEN_ANAHTARI)
      localStorage.removeItem(YONETICI_TOKEN_ANAHTARI)
      if (!yonetici) { localStorage.removeItem(TOKEN_ANAHTARI); return false }
      localStorage.setItem(TOKEN_ANAHTARI, yonetici)
      return true
    } catch { return false }
  },
}

async function istek<T>(yol: string, secenek: RequestInit = {}): Promise<T> {
  const basliklar = new Headers(secenek.headers)
  if (secenek.body && !basliklar.has('Content-Type')) basliklar.set('Content-Type', 'application/json')
  const token = auth.token()
  if (token) basliklar.set('Authorization', `Bearer ${token}`)

  const yanit = await fetch(yol, { ...secenek, headers: basliklar })

  if (yanit.status === 401) {
    auth.cikis()
    if (!location.pathname.startsWith('/giris')) location.assign('/giris')
    throw new ApiHatasi('Oturum süresi doldu.', 401)
  }

  if (!yanit.ok) {
    let mesaj = 'İstek başarısız oldu.'
    let kod: string | undefined
    try {
      const govde = await yanit.json()
      if (govde?.error) mesaj = govde.error
      kod = govde?.code
    } catch { /* gövde JSON değil */ }
    throw new ApiHatasi(mesaj, yanit.status, kod)
  }

  if (yanit.status === 204) return undefined as T
  return (await yanit.json()) as T
}

export const api = {
  giris: (kullaniciAdi: string, sifre: string) =>
    istek<{ token: string }>('/api/auth/login', { method: 'POST', body: JSON.stringify({ kullaniciAdi, sifre }) }),
  ben: () => istek<OturumKullanici>('/api/auth/ben'),
  bayi: () => istek<Bayi>('/api/bayi'),
  araclar: (grupId?: number | null) => istek<AracKonum[]>('/api/araclar' + (grupId ? `?grupId=${grupId}` : '')),
  gruplar: () => istek<Grup[]>('/api/gruplar'),
  gorunumKaydet: (ayar: GorunumAyari) => istek<void>('/api/ayarlar/gorunum', { method: 'PUT', body: JSON.stringify(ayar) }),
  gecmis: (aracId: number, baslangic: string, bitis: string, poi: boolean) =>
    istek<Gecmis>(`/api/gecmis?aracId=${aracId}&baslangic=${encodeURIComponent(baslangic)}&bitis=${encodeURIComponent(bitis)}&poi=${poi}`),
  haritaKatmanlari: () => istek<HaritaKatmanlari>('/api/harita-katmanlari'),
  raporlar: () => istek<RaporTanimi[]>('/api/raporlar'),
  raporSecenekleri: (kaynak: string) => istek<{ deger: string; ad: string }[]>(`/api/raporlar/secenekler/${kaynak}`),
  rapor: (kod: string, sorgu: URLSearchParams) => istek<RaporSonucu>(`/api/raporlar/${kod}?${sorgu}`),
  aracDetay: (id: number) => istek<AracDetay>(`/api/araclar/${id}/detay`),
  // İşlemler: kullanıcının kendi nokta grupları, noktaları, bölgeleri ve rotaları. Noktalar [[enlem, boylam], ...].
  katmanKaydet: (id: number | null, k: { ad: string; ikon: string; boyut: number; paylas: boolean }) =>
    istek<{ id?: number; mesaj: string }>(id ? `/api/katmanlar/${id}` : '/api/katmanlar', { method: id ? 'PUT' : 'POST', body: JSON.stringify(k) }),
  katmanSil: (id: number) => istek<{ mesaj: string }>(`/api/katmanlar/${id}`, { method: 'DELETE' }),
  noktaKaydet: (katmanId: number, id: number | null, n: { baslik: string; cap: number; lat: number; lon: number }) =>
    istek<{ id?: number; mesaj: string }>(id ? `/api/noktalar/${id}` : `/api/katmanlar/${katmanId}/noktalar`, { method: id ? 'PUT' : 'POST', body: JSON.stringify(n) }),
  noktaSil: (id: number) => istek<{ mesaj: string }>(`/api/noktalar/${id}`, { method: 'DELETE' }),
  sekilKaydet: (tur: 'bolgeler' | 'rotalar', id: number | null, s: { ad: string; renk: string; noktalar: [number, number][] | null }) =>
    istek<{ id?: number; mesaj: string }>(id ? `/api/${tur}/${id}` : `/api/${tur}`, { method: id ? 'PUT' : 'POST', body: JSON.stringify(s) }),
  sekilSil: (tur: 'bolgeler' | 'rotalar', id: number) => istek<{ mesaj: string }>(`/api/${tur}/${id}`, { method: 'DELETE' }),
  // Araçlar menüsü: araç ve grup yönetimi
  aracIkonlari: () => istek<{ no: number; ad: string }[]>('/api/yonetim/arac-ikonlari'),
  yonetimAraclari: () => istek<YonetimAraci[]>('/api/yonetim/araclar'),
  aracKaydi: (id: number) => istek<AracKaydi>(`/api/yonetim/araclar/${id}`),
  aracKaydet: (id: number, k: AracKaydiIstegi) => istek<{ mesaj: string }>(`/api/yonetim/araclar/${id}`, { method: 'PUT', body: JSON.stringify(k) }),
  yonetimGruplari: () => istek<YonetimGrubu[]>('/api/yonetim/gruplar'),
  grupKaydet: (id: number | null, g: { ad: string; ustId: number | null; araclar: number[] }) =>
    istek<{ id: number; mesaj: string }>(id ? `/api/yonetim/gruplar/${id}` : '/api/yonetim/gruplar', { method: id ? 'PUT' : 'POST', body: JSON.stringify(g) }),
  grupSil: (id: number) => istek<{ mesaj: string }>(`/api/yonetim/gruplar/${id}`, { method: 'DELETE' }),
  giderTurleri: () => istek<GiderTuru[]>('/api/giderler/turler'),
  giderAraclari: () => istek<YonetimAraci[]>('/api/giderler/araclar'),
  giderler: (tur: string, arac: number) => istek<GiderKaydi[]>(`/api/giderler/${tur}?arac=${arac}`),
  giderKaydet: (tur: string, id: number | null, aracId: number, alanlar: Record<string, string>) =>
    istek<{ id?: number; mesaj: string }>(id ? `/api/giderler/${tur}/${id}` : `/api/giderler/${tur}`, { method: id ? 'PUT' : 'POST', body: JSON.stringify({ aracId, alanlar }) }),
  giderSil: (tur: string, id: number) => istek<{ mesaj: string }>(`/api/giderler/${tur}/${id}`, { method: 'DELETE' }),
  cihazSagligi: () => istek<CihazSagligi>('/api/yonetim/cihaz-sagligi'),
  motorBlokaj: (aracId: number, kilitle: boolean) =>
    istek<{ mesaj: string }>(`/api/araclar/${aracId}/motor-blokaj`, { method: 'POST', body: JSON.stringify({ kilitle }) }),
  cihazProgrami: (aracId: number) => istek<CihazProgrami[]>(`/api/cihaz/program/${aracId}`),
  cihazProgramGonder: (araclar: number[], komutlar: { kod: string; durum: number; deger: number | null }[]) =>
    istek<{ mesaj: string }>('/api/cihaz/program', { method: 'PUT', body: JSON.stringify({ araclar, komutlar }) }),
  akilliBlokaj: (aracId: number) => istek<{ bas: string | null; bit: string | null }[]>(`/api/cihaz/akilli-blokaj/${aracId}`),
  akilliBlokajKaydet: (araclar: number[], gunler: { bas: string | null; bit: string | null }[]) =>
    istek<{ mesaj: string }>('/api/cihaz/akilli-blokaj', { method: 'PUT', body: JSON.stringify({ araclar, gunler }) }),
  sifreDegistir: (mevcut: string, yeni: string) =>
    istek<{ mesaj: string }>('/api/ayarlar/sifre', { method: 'PUT', body: JSON.stringify({ mevcut, yeni }) }),
  altKullanicilar: () => istek<AltKullaniciListesi>('/api/alt-kullanicilar'),
  altKullaniciAraclari: (id: number) => istek<number[]>(`/api/alt-kullanicilar/${id}/araclar`),
  altKullaniciKaydet: (id: number | null, k: { kullaniciAdi: string; sifre: string | null; yetkiler: AltYetkiler; araclar: number[] }) =>
    istek<{ id?: number; mesaj: string }>(id ? `/api/alt-kullanicilar/${id}` : '/api/alt-kullanicilar', { method: id ? 'PUT' : 'POST', body: JSON.stringify(k) }),
  altKullaniciSil: (id: number) => istek<{ mesaj: string }>(`/api/alt-kullanicilar/${id}`, { method: 'DELETE' }),
  bildirimTanimlari: () => istek<BildirimTanimlari>('/api/bildirim/tanimlar'),
  bildirimAyarlari: (aracId: number) => istek<AlarmAyari[]>(`/api/bildirim/araclar/${aracId}`),
  bildirimKaydet: (araclar: number[], alarmlar: AlarmAyari[]) =>
    istek<{ mesaj: string }>('/api/bildirim', { method: 'PUT', body: JSON.stringify({ araclar, alarmlar }) }),
  bildirimAlicilari: (tur: 'eposta' | 'sms', acik: boolean, adresler: string[]) =>
    istek<{ mesaj: string }>(`/api/bildirim/alicilar/${tur}`, { method: 'PUT', body: JSON.stringify({ acik, adresler }) }),
  gostergeler: () => istek<Gostergeler>('/api/gostergeler'),
  mesajlar: () => istek<Mesaj[]>('/api/mesajlar'),
  okunmamisMesaj: () => istek<{ sayi: number }>('/api/mesajlar/okunmamis'),
  mesajOkundu: (id: number) => istek<{ mesaj: string }>(`/api/mesajlar/${id}/okundu`, { method: 'POST' }),
  mesajSil: (id: number) => istek<{ mesaj: string }>(`/api/mesajlar/${id}`, { method: 'DELETE' }),
  dvrAraclari: () => istek<{ id: number; plaka: string; adres: string }[]>('/api/dvr'),
  destek: () => istek<{ unvan: string | null; telefon: string | null; web: string | null; whatsapp: string }>('/api/destek'),
  arizaliAraclar: () => istek<ArizaliArac[]>('/api/yonetim/arizali-araclar'),
  aktifBildirimler: () => istek<Record<string, unknown>[]>('/api/yonetim/aktif-bildirimler'),
  programTablosu: () => istek<Record<string, unknown>[]>('/api/yonetim/program-tablosu'),
  blokeliAraclar: () => istek<Record<string, unknown>[]>('/api/yonetim/blokeli-araclar'),
  // Ayarlar: ruhsat, mesai saatleri, RF-ID kartları
  ruhsatAlanlari: () => istek<{ ad: string; baslik: string; uz: number }[]>('/api/ayarlar/ruhsat-alanlari'),
  ruhsat: (id: number) => istek<{ plaka: string | null; alanlar: Record<string, string> }>(`/api/ayarlar/ruhsat/${id}`),
  ruhsatKaydet: (id: number, alanlar: Record<string, string>) => istek<{ mesaj: string }>(`/api/ayarlar/ruhsat/${id}`, { method: 'PUT', body: JSON.stringify(alanlar) }),
  /** 14 değer: Pazartesi başlangıç, bitiş, Salı ..., Pazar bitiş; "-" = mesai yok. */
  mesai: (id: number) => istek<string[]>(`/api/ayarlar/mesai/${id}`),
  mesaiKaydet: (araclar: number[], saatler: string[]) => istek<{ mesaj: string }>('/api/ayarlar/mesai', { method: 'PUT', body: JSON.stringify({ araclar, saatler }) }),
  rfidKartlari: () => istek<RfidKart[]>('/api/ayarlar/rfid'),
  rfidKaydet: (id: number, k: { adSoyad: string; ehliyetNo: string; gsmNo: string }) => istek<{ mesaj: string }>(`/api/ayarlar/rfid/${id}`, { method: 'PUT', body: JSON.stringify(k) }),
  // Gerçek cihaza komut gönderir (cihazkomut tablosuna SK yazılır).
  anlikKonumIste: (id: number) => istek<{ mesaj: string }>(`/api/araclar/${id}/anlik-konum`, { method: 'POST' }),
  // Yönetici paneli
  yoneticiKullanicilari: () => istek<YoneticiKullaniciOzeti[]>('/api/yonetici/kullanicilar-ozet'),
  yoneticiAraclari: (kullanici?: number | null) => istek<YoneticiAracSatiri[]>('/api/yonetici/araclar' + (kullanici ? `?kullanici=${kullanici}` : '')),
  yoneticiAraci: (id: number) => istek<YoneticiAracKaydi>(`/api/yonetici/araclar/${id}`),
  yoneticiAracKaydet: (id: number | null, k: YoneticiAracIstegi) =>
    istek<{ id: number | null; mesaj: string }>(id ? `/api/yonetici/araclar/${id}` : '/api/yonetici/araclar', { method: id ? 'PUT' : 'POST', body: JSON.stringify(k) }),
  yoneticiAracTasi: (id: number, t: { hedefId: number; gsm: boolean; eskiyiStogaAl: boolean }) =>
    istek<{ id: number; mesaj: string }>(`/api/yonetici/araclar/${id}/tasi`, { method: 'POST', body: JSON.stringify(t) }),
  topluAbonelik: (a: { araclar: number[]; abone: boolean; aktivasyon: string; hizmetBitis: string }) =>
    istek<{ mesaj: string }>('/api/yonetici/abonelik', { method: 'PUT', body: JSON.stringify(a) }),
  yoneticiAracSil: (id: number) => istek<{ mesaj: string }>(`/api/yonetici/araclar/${id}`, { method: 'DELETE' }),
  kullaniciOlarakGir: (id: number) => istek<{ token: string }>(`/api/yonetici/kullanici-girisi/${id}`, { method: 'POST' }),
  yoneticiKullaniciListesi: () => istek<YoneticiKullaniciSatiri[]>('/api/yonetici/kullanicilar'),
  yoneticiKullanici: (id: number) => istek<YoneticiKullaniciKaydi>(`/api/yonetici/kullanicilar/${id}`),
  yoneticiKullaniciKaydet: (id: number | null, k: YoneticiKullaniciIstegi) =>
    istek<{ id: number; mesaj: string }>(id ? `/api/yonetici/kullanicilar/${id}` : '/api/yonetici/kullanicilar', { method: id ? 'PUT' : 'POST', body: JSON.stringify(k) }),
  yoneticiKullaniciSil: (id: number) => istek<{ mesaj: string }>(`/api/yonetici/kullanicilar/${id}`, { method: 'DELETE' }),
  yoneticiFirmalari: () => istek<YoneticiFirmaSatiri[]>('/api/yonetici/firmalar'),
  yoneticiFirma: (id: number) => istek<YoneticiFirmaKaydi>(`/api/yonetici/firmalar/${id}`),
  yoneticiFirmaKaydet: (id: number | null, f: YoneticiFirmaIstegi) =>
    istek<{ id: number; mesaj: string }>(id ? `/api/yonetici/firmalar/${id}` : '/api/yonetici/firmalar', { method: id ? 'PUT' : 'POST', body: JSON.stringify(f) }),
  yoneticiRaporlari: () => istek<YoneticiRaporTanimi[]>('/api/yonetici/raporlar'),
  yoneticiRapor: (kod: string, sorgu: URLSearchParams) =>
    istek<{ kod: string; baslik: string; kolonlar: YoneticiRaporTanimi['kolonlar']; satirlar: Record<string, unknown>[] }>(`/api/yonetici/raporlar/${kod}?${sorgu}`),
  yoneticiKartlari: (kullanici: number) => istek<YoneticiKart[]>(`/api/yonetici/kartlar?kullanici=${kullanici}`),
  yoneticiKartKaydet: (id: number | null, k: { kullaniciId: number; kartNo: string; adSoyad: string; ehliyetNo: string; gsmNo: string }) =>
    istek<{ id: number; mesaj: string }>(id ? `/api/yonetici/kartlar/${id}` : '/api/yonetici/kartlar', { method: id ? 'PUT' : 'POST', body: JSON.stringify(k) }),
  yoneticiKartSil: (id: number) => istek<{ mesaj: string }>(`/api/yonetici/kartlar/${id}`, { method: 'DELETE' }),
  firmaBorcKaydet: (id: number, borc: number, aciklama: string) =>
    istek<{ mesaj: string }>(`/api/yonetici/firmalar/${id}/borc`, { method: 'PUT', body: JSON.stringify({ borc, aciklama }) }),
  yoneticiMesajGonder: (m: { kime: number | null; herkese: boolean; baslik: string; mesaj: string }) =>
    istek<{ mesaj: string }>('/api/yonetici/mesajlar', { method: 'POST', body: JSON.stringify(m) }),
  yoneticiYetkileri: () => istek<{
    kodlar: { kod: string; grup: string; baslik: string }[]
    yoneticiler: { id: number; kullaniciAdi: string; yetkiler: string[]; sonIslem: string | null }[]
  }>('/api/yonetici/yetkiler'),
  yoneticiYetkiKaydet: (id: number, yetkiler: string[]) =>
    istek<{ mesaj: string }>(`/api/yonetici/yetkiler/${id}`, { method: 'PUT', body: JSON.stringify({ yetkiler }) }),
  yoneticiFirmaSil: (id: number) => istek<{ mesaj: string }>(`/api/yonetici/firmalar/${id}`, { method: 'DELETE' }),
}

export type YoneticiKullaniciSatiri = {
  id: number; kullaniciAdi: string; firma: string | null; anaHesap: string | null; aktif: boolean
  sonIslem: string | null; aracSayisi: number; altSayisi: number
}
export type KullaniciYetkileri = {
  harita: boolean; komut: boolean; grupYonetimi: boolean; aracYonetimi: boolean; cihazProgramlama: boolean; raporlar: boolean
  cokluGiris: boolean; epostaOnay: boolean; webServis: boolean
}
export type YoneticiKullaniciIstegi = {
  kullaniciAdi: string; sifre: string | null; firmaKodu: string; aktif: boolean; altKullaniciLimiti: number; smsKredi: number; etiket: number
  epostaBildirim: boolean; epostalar: string[]; smsBildirim: boolean; gsmler: string[]; yetkiler: KullaniciYetkileri; araclar: number[]
}
export type YoneticiKullaniciKaydi = Omit<YoneticiKullaniciIstegi, 'sifre' | 'epostalar' | 'gsmler' | 'firmaKodu'> & {
  id: number; firmaKodu: string | null; anaHesapId: number | null; epostalar: (string | null)[]; gsmler: (string | null)[]
  sonIslem: string | null; kayitTarihi: string | null
}
export type YoneticiFirmaSatiri = { id: number; firmaKodu: string; unvan: string | null; sehir: string | null; aktif: boolean; kullaniciSayisi: number }
export type YoneticiFirmaIstegi = {
  firmaKodu: string; unvan: string; adres: string; sehir: string; tel: string; fax: string; yetkili: string; vergiNo: string
  eposta: string; web: string; aciklama: string; aktif: boolean; bayi: string
}
export type YoneticiFirmaKaydi = { [K in keyof YoneticiFirmaIstegi]: YoneticiFirmaIstegi[K] extends string ? string | null : YoneticiFirmaIstegi[K] } & {
  id: number; borc: number; kayitTarihi: string | null; kullanicilar: { id: number; kullaniciAdi: string; aktif: boolean }[]
}

export type YoneticiKullaniciOzeti = { id: number; kullaniciAdi: string; firma: string | null; ana: boolean; aktif: boolean }
export type YoneticiAracSatiri = {
  id: number; cihazId: string; plaka: string | null; abone: boolean; gsm: string | null; imei: string | null
  hizmetBitis: string | null; sonSinyal: string | null; kullaniciSayisi: number
}
/** Yönetici araç formu. Tarihler yyyy-MM-dd. aboneligiUygula: hizmet tarihleri bu kullanıcının tüm araçlarına da yazılır. */
export type YoneticiAracIstegi = {
  cihazId: string; gsm: string | null; imei: string | null; dvrAdresi: string | null
  plaka: string | null; aracSahibi: string | null; aracCinsi: string | null; aracMarkasi: string | null; aracTipi: string | null
  surucu: string | null; aciklama: string | null; ikon: number
  muayene1: string | null; muayene2: string | null; sigorta1: string | null; sigorta2: string | null
  kasko1: string | null; kasko2: string | null; egzoz1: string | null; egzoz2: string | null
  abone: boolean; aktivasyon: string | null; hizmetBitis: string | null; durumAciklama: string | null; aboneligiUygula: number | null
  pts: boolean; fms: boolean; motorBlokaj: boolean; kullanicilar: number[]
}
export type YoneticiAracKaydi = Omit<YoneticiAracIstegi, 'kullanicilar' | 'aboneligiUygula'> & {
  id: number; cihazTipi: string | null; motor: number; kayitTarihi: string | null; ilkSinyal: string | null; sonSinyal: string | null
  kullanicilar: { id: number; kullaniciAdi: string; firma: string | null; ana: boolean }[]
}

export type GostergeSirasi = { id: number; plaka: string; deger: number }
export type Gostergeler = {
  durum: { hareketli: number; rolanti: number; park: number; veriYok: number; toplam: number }
  alarmlar: { kod: string; ad: string; adet: number }[]
  mesafe: { toplamKm: number; ortalamaKm: number; mesaiIciKm: number; mesaiDisiKm: number; enCok: GostergeSirasi[] }
  hiz: { maks: number; ortalama: number; enCok: GostergeSirasi[] }
}

export type Mesaj = { id: number; tarih: string; kimden: string | null; baslik: string | null; mesaj: string | null; okundu: boolean }

export type AlarmTanimi = {
  kod: string; baslik: string; durumlar: { deger: string; ad: string }[]
  sayi1: string | null; sayi1Min: number; sayi2: string | null; saat: boolean; bolge: boolean; rota: boolean
}
export type AlarmAyari = {
  kod: string; durum: number; sayi1: number | null; sayi2: number | null; bas: string | null; bit: string | null
  rota: number | null; bolgeler: number[] | null; eposta: boolean; sms: boolean
}
export type BildirimTanimlari = {
  alarmlar: AlarmTanimi[]
  eposta: { acik: boolean; adresler: string[] }
  sms: { acik: boolean; adresler: string[] }
  bolgeler: { id: number; ad: string }[]
  rotalar: { id: number; ad: string }[]
}

export type AltYetkiler = { harita: boolean; aracYonetimi: boolean; cihazProgramlama: boolean; grupYonetimi: boolean; raporlar: boolean }
export type AltKullaniciListesi = {
  limit: number
  verilebilir: AltYetkiler
  kullanicilar: { id: number; kullaniciAdi: string; yetkiler: AltYetkiler; aracSayisi: number }[]
}

export type CihazProgrami = { kod: string; baslik: string; birim: string; min: number; durum: number; deger: number | null; bekliyor: boolean; tarih: string | null }

export type YoneticiRaporTanimi = {
  kod: string; baslik: string; aciklama: string; azamiGun: number
  parametreler: { ad: string; baslik: string; tur: 'kullanici' | 'tarih' | 'secim'; secenekler: { deger: string; ad: string }[] | null; varsayilan: string | null }[]
  kolonlar: { ad: string; baslik: string; tur: 'metin' | 'sayi' | 'tarih' | 'gun' }[]
}

export type YoneticiKart = { id: number; kartNo: string; adSoyad: string | null; ehliyetNo: string | null; gsmNo: string | null; kayitTarihi: string | null }
