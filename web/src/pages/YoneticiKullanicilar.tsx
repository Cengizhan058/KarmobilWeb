import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { LogIn, Plus, Save, Search, Trash2, UserRound, Users } from 'lucide-react'
import {
  api, auth, type KullaniciYetkileri, type YoneticiAracSatiri, type YoneticiFirmaSatiri, type YoneticiKullaniciIstegi,
  type YoneticiKullaniciKaydi, type YoneticiKullaniciSatiri,
} from '../api/client.ts'
import { tamZaman } from '../lib/arac.ts'
import { useKullanici } from '../components/Duzen.tsx'

type Mesaj = { tur: 'ok' | 'hata'; metin: string } | null
type Form = YoneticiKullaniciIstegi & { id: number | null; sifre2: string; kayit: YoneticiKullaniciKaydi | null }

const YETKILER: { ad: keyof KullaniciYetkileri; baslik: string; kod?: string }[] = [
  { ad: 'harita', baslik: 'Harita' },
  { ad: 'komut', baslik: 'Komut gönderme' },
  { ad: 'aracYonetimi', baslik: 'Araç yönetimi' },
  { ad: 'grupYonetimi', baslik: 'Grup yönetimi' },
  { ad: 'cihazProgramlama', baslik: 'Cihaz programlama' },
  { ad: 'raporlar', baslik: 'Raporlar' },
  { ad: 'cokluGiris', baslik: 'Aynı anda çoklu giriş' },
  { ad: 'epostaOnay', baslik: 'E-posta onayı' },
  { ad: 'webServis', baslik: 'Web servis', kod: 'WS' },
]
const ETIKETLER = ['Plaka', 'Cihaz ID', 'Sürücü', 'Hız']

const bosYetki: KullaniciYetkileri = {
  harita: true, komut: true, grupYonetimi: true, aracYonetimi: true, cihazProgramlama: false, raporlar: true,
  cokluGiris: true, epostaOnay: false, webServis: false,
}
const bosForm = (): Form => ({
  id: null, kayit: null, kullaniciAdi: '', sifre: '', sifre2: '', firmaKodu: '', aktif: true, altKullaniciLimiti: 0, smsKredi: 0, etiket: 0,
  epostaBildirim: false, epostalar: ['', '', ''], smsBildirim: false, gsmler: ['', '', ''], yetkiler: bosYetki, araclar: [],
})
const formdan = (k: YoneticiKullaniciKaydi): Form => ({
  ...k, kayit: k, sifre: '', sifre2: '', firmaKodu: k.firmaKodu ?? '',
  epostalar: k.epostalar.map(e => e ?? ''), gsmler: k.gsmler.map(g => g ?? ''),
})

/** Yönetim → Kullanıcı Yönetimi (eski admins/kullaniciAyar.asp): müşteri hesapları, yetkiler, bildirim adresleri, araçlar. */
export default function YoneticiKullanicilar() {
  const kullanici = useKullanici()
  const yetki = (kod: string) => kullanici.yoneticiYetkileri.includes(kod)
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const [liste, setListe] = useState<YoneticiKullaniciSatiri[]>([])
  const [firmalar, setFirmalar] = useState<YoneticiFirmaSatiri[]>([])
  const [araclar, setAraclar] = useState<YoneticiAracSatiri[]>([])
  const [ara, setAra] = useState('')
  const [aAra, setAAra] = useState('')
  const [form, setForm] = useState<Form | null>(null)
  const [mesaj, setMesaj] = useState<Mesaj>(null)
  const [mesgul, setMesgul] = useState(false)
  const seciliId = Number(params.get('kullanici')) || null

  const yenile = () => api.yoneticiKullaniciListesi().then(setListe).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  useEffect(() => {
    yenile()
    api.yoneticiFirmalari().then(setFirmalar).catch(() => { /* firma listesi boş */ })
    api.yoneticiAraclari().then(setAraclar).catch(() => { /* araç listesi boş */ })
  }, [])
  useEffect(() => {
    if (!seciliId) return
    setForm(null)
    api.yoneticiKullanici(seciliId).then(k => setForm(formdan(k))).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  }, [seciliId])

  const suzulmus = useMemo(() => {
    const q = ara.trim().toLocaleUpperCase('tr-TR')
    return q ? liste.filter(k => `${k.kullaniciAdi} ${k.firma ?? ''} ${k.anaHesap ?? ''}`.toLocaleUpperCase('tr-TR').includes(q)) : liste
  }, [liste, ara])

  // Seçili araçlar önce; arama plaka / cihaz ID.
  const aracListesi = useMemo(() => {
    const q = aAra.trim().toLocaleUpperCase('tr-TR')
    const secili = new Set(form?.araclar ?? [])
    return araclar
      .filter(a => !q || `${a.plaka ?? ''} ${a.cihazId}`.toLocaleUpperCase('tr-TR').includes(q))
      .sort((x, y) => Number(secili.has(y.id)) - Number(secili.has(x.id)))
  }, [araclar, aAra, form?.araclar])

  const alan = <K extends keyof Form>(ad: K, deger: Form[K]) => setForm(f => (f ? { ...f, [ad]: deger } : f))

  const kaydet = async (e: FormEvent) => {
    e.preventDefault()
    if (!form) return
    if (form.sifre !== form.sifre2) { setMesaj({ tur: 'hata', metin: 'Şifre tekrarı aynı olmalı.' }); return }
    setMesgul(true); setMesaj(null)
    try {
      const { id, sifre2: _s, kayit: _k, ...istek } = form
      const r = await api.yoneticiKullaniciKaydet(id, { ...istek, sifre: form.sifre || null })
      setMesaj({ tur: 'ok', metin: r.mesaj })
      await yenile()
      setParams({ kullanici: String(r.id) })
      setForm(formdan(await api.yoneticiKullanici(r.id)))
    } catch (err) {
      setMesaj({ tur: 'hata', metin: err instanceof Error ? err.message : 'Kaydedilemedi.' })
    } finally { setMesgul(false) }
  }

  const sil = async () => {
    if (!form?.id || !confirm(`${form.kullaniciAdi} hesabı silinecek. Araç atamaları ve grupları da silinir. Onaylıyor musunuz?`)) return
    try {
      const r = await api.yoneticiKullaniciSil(form.id)
      setMesaj({ tur: 'ok', metin: r.mesaj }); setForm(null); setParams({}); yenile()
    } catch (e) { setMesaj({ tur: 'hata', metin: (e as Error).message }) }
  }

  const girisYap = async () => {
    if (!form?.id || !confirm(`${form.kullaniciAdi} hesabına geçilecek. Yaptığınız işlemler o kullanıcının hesabında olur. Devam edilsin mi?`)) return
    try {
      auth.vekilGir((await api.kullaniciOlarakGir(form.id)).token)
      navigate('/', { replace: true }); location.reload()
    } catch (e) { setMesaj({ tur: 'hata', metin: (e as Error).message }) }
  }

  const duzenlenebilir = form ? (form.id ? yetki('HD') : yetki('HE')) : false

  return (
    <div className="gecmis-sayfa">
      <aside className="gecmis-form yonetim-liste">
        <h3>Kullanıcılar <small className="soluk">{suzulmus.length}</small></h3>
        {yetki('HE') && <button className="ikincil-dugme tam" onClick={() => { setMesaj(null); setParams({}); setForm(bosForm()) }}><Plus size={15} />Yeni kullanıcı</button>}
        <label className="arama-kutu"><Search size={15} /><input placeholder="Kullanıcı / firma ara" value={ara} onChange={e => setAra(e.target.value)} /></label>
        <ul className="islem-liste uzun">
          {suzulmus.map(k => (
            <li key={k.id} className={form?.id === k.id ? 'secili' : ''} onClick={() => { setMesaj(null); setParams({ kullanici: String(k.id) }) }}
              title={k.anaHesap ? `${k.anaHesap} hesabının alt kullanıcısı` : 'Ana hesap'}>
              {k.anaHesap ? <UserRound size={16} /> : <Users size={16} />}
              <span className={k.aktif ? undefined : 'soluk'}>{k.firma ? `${k.firma} · ` : ''}{k.kullaniciAdi}</span>
              <small>{k.aracSayisi} araç</small>
            </li>
          ))}
          {!suzulmus.length && <li className="bos">Kullanıcı bulunamadı.</li>}
        </ul>
      </aside>

      <section className="gecmis-icerik yonetim-icerik">
        <div className="yonetim-form">
          <h2><Users size={20} />{form?.id ? form.kayit?.kullaniciAdi : form ? 'Yeni kullanıcı' : 'Kullanıcı yönetimi'}</h2>
          {mesaj && <div className={mesaj.tur === 'ok' ? 'bilgi-kutu' : 'uyari-kutu'}>{mesaj.metin}</div>}
          {!form && <div className="yapim kucuk"><Users size={36} /><p>{seciliId ? 'Yükleniyor…' : 'Soldan bir kullanıcı seçin ya da yeni kullanıcı oluşturun.'}</p></div>}
          {form && (
            <form onSubmit={kaydet}>
              <fieldset disabled={!duzenlenebilir}>
                <legend>Hesap</legend>
                <div className="izgara-4">
                  <label className="alan"><span>Kullanıcı adı *</span>
                    <input className="secim" required minLength={3} autoComplete="off" value={form.kullaniciAdi} onChange={e => alan('kullaniciAdi', e.target.value)} />
                  </label>
                  <label className="alan"><span>Şifre{form.id ? ' (değişmeyecekse boş)' : ' *'}</span>
                    <input className="secim" type="password" autoComplete="new-password" required={!form.id} minLength={6} value={form.sifre ?? ''} onChange={e => alan('sifre', e.target.value)} />
                  </label>
                  <label className="alan"><span>Şifre (tekrar)</span>
                    <input className="secim" type="password" autoComplete="new-password" required={!form.id || !!form.sifre} value={form.sifre2} onChange={e => alan('sifre2', e.target.value)} />
                  </label>
                  <label className="alan"><span>Firma *</span>
                    <select className="secim" required value={form.firmaKodu} onChange={e => alan('firmaKodu', e.target.value)}>
                      <option value="">Seçiniz</option>
                      {firmalar.map(f => <option key={f.id} value={f.firmaKodu}>{f.firmaKodu}{f.unvan && f.unvan !== f.firmaKodu ? ` · ${f.unvan}` : ''}</option>)}
                    </select>
                  </label>
                  <label className="alan"><span>Alt kullanıcı sınırı</span>
                    <input className="secim" type="number" min={0} max={500} value={form.altKullaniciLimiti} onChange={e => alan('altKullaniciLimiti', Number(e.target.value) || 0)} />
                  </label>
                  <label className="alan"><span>SMS kredisi</span>
                    <input className="secim" type="number" min={0} value={form.smsKredi} onChange={e => alan('smsKredi', Number(e.target.value) || 0)} />
                  </label>
                  <label className="alan"><span>Araç etiketi</span>
                    <select className="secim" value={form.etiket} onChange={e => alan('etiket', Number(e.target.value))}>
                      {ETIKETLER.map((x, i) => <option key={x} value={i}>{x}</option>)}
                    </select>
                  </label>
                  {form.kayit && <label className="alan"><span>Son işlem</span><input className="secim" disabled value={form.kayit.sonIslem ? tamZaman(form.kayit.sonIslem) : '-'} /></label>}
                </div>
                <label className="onay-satir"><input type="checkbox" checked={form.aktif} onChange={e => alan('aktif', e.target.checked)} />Hesap aktif (pasif hesap giriş yapamaz)</label>
                {form.kayit?.anaHesapId && <p className="kucuk-not">Bu hesap bir ana hesabın alt kullanıcısıdır; araçları normalde ana hesap kendi ekranından seçer.</p>}
              </fieldset>

              <fieldset disabled={!duzenlenebilir}>
                <legend>Yetkiler</legend>
                <div className="izgara-4">
                  {YETKILER.map(y => (
                    <label key={y.ad} className="onay-satir" title={y.kod && !yetki(y.kod) ? 'Bu yetkiyi vermek için yönetici yetkiniz yok.' : undefined}>
                      <input type="checkbox" disabled={!!y.kod && !yetki(y.kod)} checked={form.yetkiler[y.ad]}
                        onChange={e => alan('yetkiler', { ...form.yetkiler, [y.ad]: e.target.checked })} />{y.baslik}
                    </label>
                  ))}
                </div>
              </fieldset>

              <fieldset disabled={!duzenlenebilir}>
                <legend>Bildirim alıcıları</legend>
                <div className="izgara-4">
                  {form.epostalar.map((v, i) => (
                    <label key={'e' + i} className="alan"><span>E-posta {i + 1}</span>
                      <input className="secim" type="email" value={v} onChange={e => alan('epostalar', form.epostalar.map((x, j) => (j === i ? e.target.value : x)))} />
                    </label>
                  ))}
                  <label className="onay-satir"><input type="checkbox" checked={form.epostaBildirim} onChange={e => alan('epostaBildirim', e.target.checked)} />E-posta bildirimi açık</label>
                  {form.gsmler.map((v, i) => (
                    <label key={'g' + i} className="alan"><span>GSM {i + 1}</span>
                      <input className="secim" inputMode="tel" placeholder="5xxxxxxxxx" value={v} onChange={e => alan('gsmler', form.gsmler.map((x, j) => (j === i ? e.target.value : x)))} />
                    </label>
                  ))}
                  <label className="onay-satir"><input type="checkbox" checked={form.smsBildirim} onChange={e => alan('smsBildirim', e.target.checked)} />SMS bildirimi açık</label>
                </div>
              </fieldset>

              <fieldset disabled={!duzenlenebilir || !yetki('HC')}>
                <legend>Araçlar ({form.araclar.length}){yetki('HC') ? '' : ' (araç atama yetkiniz yok)'}</legend>
                <div className="grup-arac-ust">
                  <label className="arama-kutu"><Search size={15} /><input placeholder="Plaka / cihaz ID ara" value={aAra} onChange={e => setAAra(e.target.value)} /></label>
                  <button type="button" className="ikincil-dugme" onClick={() => alan('araclar', [])}>Temizle</button>
                </div>
                <div className="grup-araclar">
                  {aracListesi.map(a => (
                    <label key={a.id} className="onay-satir" title={a.cihazId}>
                      <input type="checkbox" checked={form.araclar.includes(a.id)} onChange={e =>
                        alan('araclar', e.target.checked ? [...form.araclar, a.id] : form.araclar.filter(x => x !== a.id))} />
                      <span className={a.abone ? undefined : 'soluk'}>{a.plaka ?? a.cihazId}</span>
                    </label>
                  ))}
                </div>
              </fieldset>

              <div className="grup-arac-ust">
                {duzenlenebilir && <button className="ana-dugme genislik-oto" disabled={mesgul}>{mesgul ? <span className="donen" /> : <><Save size={16} />Kaydet</>}</button>}
                {form.id && yetki('HS') && <button type="button" className="ikincil-dugme tehlike" onClick={sil}><Trash2 size={15} />Kullanıcıyı sil</button>}
                {form.id && form.kayit?.aktif && <button type="button" className="ikincil-dugme" onClick={girisYap}><LogIn size={15} />Kullanıcı olarak giriş</button>}
              </div>
            </form>
          )}
        </div>
      </section>
    </div>
  )
}
