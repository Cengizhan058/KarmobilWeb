import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Building2, Plus, Save, Search, Trash2 } from 'lucide-react'
import { api, type YoneticiFirmaIstegi, type YoneticiFirmaKaydi, type YoneticiFirmaSatiri } from '../api/client.ts'
import { tamZaman } from '../lib/arac.ts'
import { useKullanici } from '../components/Duzen.tsx'

type Mesaj = { tur: 'ok' | 'hata'; metin: string } | null
type Form = YoneticiFirmaIstegi & { id: number | null; kayit: YoneticiFirmaKaydi | null }

const ALANLAR: { ad: keyof YoneticiFirmaIstegi; baslik: string; uz: number; tur?: string }[] = [
  { ad: 'unvan', baslik: 'Ünvan *', uz: 250 },
  { ad: 'yetkili', baslik: 'Yetkili', uz: 150 },
  { ad: 'tel', baslik: 'Telefon', uz: 45 },
  { ad: 'fax', baslik: 'Faks', uz: 45 },
  { ad: 'eposta', baslik: 'E-posta', uz: 250, tur: 'email' },
  { ad: 'web', baslik: 'Web adresi', uz: 250 },
  { ad: 'vergiNo', baslik: 'Vergi no', uz: 50 },
  { ad: 'sehir', baslik: 'Şehir', uz: 45 },
  { ad: 'adres', baslik: 'Adres', uz: 250 },
  { ad: 'aciklama', baslik: 'Açıklama', uz: 250 },
]

const bosForm = (): Form => ({
  id: null, kayit: null, firmaKodu: '', unvan: '', adres: '', sehir: '', tel: '', fax: '', yetkili: '', vergiNo: '',
  eposta: '', web: '', aciklama: '', aktif: true, bayi: '',
})
const formdan = (f: YoneticiFirmaKaydi): Form => ({
  id: f.id, kayit: f, aktif: f.aktif, firmaKodu: f.firmaKodu ?? '', unvan: f.unvan ?? '', adres: f.adres ?? '', sehir: f.sehir ?? '',
  tel: f.tel ?? '', fax: f.fax ?? '', yetkili: f.yetkili ?? '', vergiNo: f.vergiNo ?? '', eposta: f.eposta ?? '', web: f.web ?? '',
  aciklama: f.aciklama ?? '', bayi: f.bayi ?? '',
})

/** Yönetim → Firma Yönetimi (eski admins/firmalar.asp). Kullanıcılar firmaya FIRMAKODU ile bağlıdır. */
export default function YoneticiFirmalar() {
  const kullanici = useKullanici()
  const yetki = (kod: string) => kullanici.yoneticiYetkileri.includes(kod)
  const [params, setParams] = useSearchParams()
  const [liste, setListe] = useState<YoneticiFirmaSatiri[]>([])
  const [ara, setAra] = useState('')
  const [form, setForm] = useState<Form | null>(null)
  const [mesaj, setMesaj] = useState<Mesaj>(null)
  const [mesgul, setMesgul] = useState(false)
  const seciliId = Number(params.get('firma')) || null

  const yenile = () => api.yoneticiFirmalari().then(setListe).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  useEffect(() => { yenile() }, [])
  useEffect(() => {
    if (!seciliId) return
    setForm(null)
    api.yoneticiFirma(seciliId).then(f => setForm(formdan(f))).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  }, [seciliId])

  const suzulmus = useMemo(() => {
    const q = ara.trim().toLocaleUpperCase('tr-TR')
    return q ? liste.filter(f => `${f.firmaKodu} ${f.unvan ?? ''} ${f.sehir ?? ''}`.toLocaleUpperCase('tr-TR').includes(q)) : liste
  }, [liste, ara])

  const alan = <K extends keyof Form>(ad: K, deger: Form[K]) => setForm(f => (f ? { ...f, [ad]: deger } : f))

  const kaydet = async (e: FormEvent) => {
    e.preventDefault()
    if (!form) return
    const durumDegisti = form.kayit && form.kayit.aktif !== form.aktif && form.kayit.kullanicilar.length > 0
    if (durumDegisti && !confirm(`Firma ${form.aktif ? 'aktif' : 'pasif'} yapılıyor. Firmanın ${form.kayit!.kullanicilar.length} kullanıcı hesabı da ${form.aktif ? 'açılacak' : 'kapatılacak (giriş yapamaz)'}. Onaylıyor musunuz?`)) return
    setMesgul(true); setMesaj(null)
    try {
      const { id, kayit: _k, ...istek } = form
      const r = await api.yoneticiFirmaKaydet(id, istek)
      setMesaj({ tur: 'ok', metin: r.mesaj })
      await yenile()
      setParams({ firma: String(r.id) })
      setForm(formdan(await api.yoneticiFirma(r.id)))
    } catch (err) {
      setMesaj({ tur: 'hata', metin: err instanceof Error ? err.message : 'Kaydedilemedi.' })
    } finally { setMesgul(false) }
  }

  const sil = async () => {
    if (!form?.id || !confirm(`${form.firmaKodu} firması silinecek. Onaylıyor musunuz?`)) return
    try {
      const r = await api.yoneticiFirmaSil(form.id)
      setMesaj({ tur: 'ok', metin: r.mesaj }); setForm(null); setParams({}); yenile()
    } catch (e) { setMesaj({ tur: 'hata', metin: (e as Error).message }) }
  }

  const duzenlenebilir = form ? (form.id ? yetki('FD') : yetki('FE')) : false

  return (
    <div className="gecmis-sayfa">
      <aside className="gecmis-form yonetim-liste">
        <h3>Firmalar <small className="soluk">{suzulmus.length}</small></h3>
        {yetki('FE') && <button className="ikincil-dugme tam" onClick={() => { setMesaj(null); setParams({}); setForm(bosForm()) }}><Plus size={15} />Yeni firma</button>}
        <label className="arama-kutu"><Search size={15} /><input placeholder="Firma kodu / ünvan ara" value={ara} onChange={e => setAra(e.target.value)} /></label>
        <ul className="islem-liste uzun">
          {suzulmus.map(f => (
            <li key={f.id} className={form?.id === f.id ? 'secili' : ''} onClick={() => { setMesaj(null); setParams({ firma: String(f.id) }) }}>
              <Building2 size={16} className={f.aktif ? undefined : 'soluk'} />
              <span className={f.aktif ? undefined : 'soluk'}>{f.firmaKodu}</span>
              <small>{f.kullaniciSayisi} kullanıcı</small>
            </li>
          ))}
          {!suzulmus.length && <li className="bos">Firma bulunamadı.</li>}
        </ul>
      </aside>

      <section className="gecmis-icerik yonetim-icerik">
        <div className="yonetim-form">
          <h2><Building2 size={20} />{form?.id ? form.kayit?.firmaKodu : form ? 'Yeni firma' : 'Firma yönetimi'}</h2>
          {mesaj && <div className={mesaj.tur === 'ok' ? 'bilgi-kutu' : 'uyari-kutu'}>{mesaj.metin}</div>}
          {!form && <div className="yapim kucuk"><Building2 size={36} /><p>{seciliId ? 'Yükleniyor…' : 'Soldan bir firma seçin ya da yeni firma ekleyin.'}</p></div>}
          {form && (
            <form onSubmit={kaydet}>
              <fieldset disabled={!duzenlenebilir}>
                <legend>Firma bilgileri</legend>
                <div className="izgara-4">
                  <label className="alan"><span>Firma kodu {form.id ? '' : '*'}</span>
                    <input className="secim" required={!form.id} disabled={!!form.id} maxLength={45} value={form.firmaKodu}
                      title={form.id ? 'Kullanıcılar firmaya bu kodla bağlı; değiştirilemez.' : undefined} onChange={e => alan('firmaKodu', e.target.value.trim())} />
                  </label>
                  {ALANLAR.map(a => (
                    <label key={a.ad} className="alan"><span>{a.baslik}</span>
                      <input className="secim" type={a.tur ?? 'text'} maxLength={a.uz} required={a.ad === 'unvan'} value={String(form[a.ad])}
                        onChange={e => alan(a.ad, e.target.value)} />
                    </label>
                  ))}
                  <label className="alan"><span>Bayi kodu</span>
                    <input className="secim" maxLength={50} disabled={!yetki('BA')} value={form.bayi} onChange={e => alan('bayi', e.target.value)}
                      title={yetki('BA') ? undefined : 'Bayi atama yetkiniz yok.'} />
                  </label>
                  {form.kayit && <label className="alan"><span>Kayıt tarihi</span><input className="secim" disabled value={form.kayit.kayitTarihi ? tamZaman(form.kayit.kayitTarihi) : '-'} /></label>}
                </div>
                <label className="onay-satir"><input type="checkbox" checked={form.aktif} onChange={e => alan('aktif', e.target.checked)} />
                  Firma aktif (değiştirilirse firmanın tüm kullanıcı hesapları da açılır / kapanır)
                </label>
              </fieldset>

              {form.kayit && yetki('FB') && <BorcAlani firma={form.kayit} onKayit={async m => { setMesaj({ tur: 'ok', metin: m }); setForm(formdan(await api.yoneticiFirma(form.kayit!.id))) }}
                onHata={m => setMesaj({ tur: 'hata', metin: m })} />}

              {form.kayit && (
                <fieldset>
                  <legend>Kullanıcılar ({form.kayit.kullanicilar.length})</legend>
                  <div className="grup-araclar">
                    {form.kayit.kullanicilar.map(u => (
                      <Link key={u.id} className={'onay-satir' + (u.aktif ? '' : ' soluk')} to={`/yonetici/kullanicilar?kullanici=${u.id}`}>{u.kullaniciAdi}</Link>
                    ))}
                    {!form.kayit.kullanicilar.length && <span className="soluk">Bu firmaya bağlı kullanıcı yok.</span>}
                  </div>
                </fieldset>
              )}

              <div className="grup-arac-ust">
                {duzenlenebilir && <button className="ana-dugme genislik-oto" disabled={mesgul}>{mesgul ? <span className="donen" /> : <><Save size={16} />Kaydet</>}</button>}
                {form.id && yetki('FS') && <button type="button" className="ikincil-dugme tehlike" onClick={sil}><Trash2 size={15} />Firmayı sil</button>}
              </div>
            </form>
          )}
        </div>
      </section>
    </div>
  )
}

/** Firma borç girişi (eski firmalar-muhasebe.asp, yetki FB). Açıklama firma açıklamasıyla aynı alandır (firmalar.ACIKLAMA). */
function BorcAlani({ firma, onKayit, onHata }: { firma: YoneticiFirmaKaydi; onKayit: (m: string) => void; onHata: (m: string) => void }) {
  const [borc, setBorc] = useState(String(firma.borc))
  const [aciklama, setAciklama] = useState(firma.aciklama ?? '')
  const [mesgul, setMesgul] = useState(false)
  useEffect(() => { setBorc(String(firma.borc)); setAciklama(firma.aciklama ?? '') }, [firma])

  const kaydet = async () => {
    setMesgul(true)
    try { onKayit((await api.firmaBorcKaydet(firma.id, Number(borc) || 0, aciklama)).mesaj) }
    catch (e) { onHata((e as Error).message) } finally { setMesgul(false) }
  }

  return (
    <fieldset>
      <legend>Borç</legend>
      <div className="grup-arac-ust">
        <label className="alan"><span>Borç tutarı (TL)</span><input className="secim" type="number" min={0} step={1} value={borc} onChange={e => setBorc(e.target.value)} /></label>
        <label className="alan" style={{ flex: 1 }}><span>Açıklama</span><input className="secim" maxLength={250} value={aciklama} onChange={e => setAciklama(e.target.value)} /></label>
        <button type="button" className="ikincil-dugme" disabled={mesgul} onClick={kaydet}><Save size={15} />Borcu kaydet</button>
      </div>
    </fieldset>
  )
}
