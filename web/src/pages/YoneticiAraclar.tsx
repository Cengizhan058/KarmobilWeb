import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { ArrowRightLeft, CarFront, LogIn, Plus, Save, Search, Trash2 } from 'lucide-react'
import {
  api, auth, type YoneticiAracIstegi, type YoneticiAracKaydi, type YoneticiAracSatiri, type YoneticiKullaniciOzeti,
} from '../api/client.ts'
import { tamZaman } from '../lib/arac.ts'
import { useKullanici } from '../components/Duzen.tsx'
import AracRozeti from '../components/AracRozeti.tsx'

type Mesaj = { tur: 'ok' | 'hata'; metin: string } | null
type Form = YoneticiAracIstegi & { id: number | null; kayit: YoneticiAracKaydi | null }

const BELGELER = [
  { ad: 'Muayene', b: 'muayene1', s: 'muayene2' },
  { ad: 'Sigorta', b: 'sigorta1', s: 'sigorta2' },
  { ad: 'Kasko', b: 'kasko1', s: 'kasko2' },
  { ad: 'Egzoz', b: 'egzoz1', s: 'egzoz2' },
] as const

const bugun = () => new Date().toISOString().slice(0, 10)
const birYilSonra = () => { const d = new Date(); d.setFullYear(d.getFullYear() + 1); return d.toISOString().slice(0, 10) }

const bosForm = (): Form => ({
  id: null, kayit: null, cihazId: '', gsm: '', imei: '', dvrAdresi: '', plaka: '', aracSahibi: '', aracCinsi: '', aracMarkasi: '',
  aracTipi: '', surucu: '', aciklama: '', ikon: 1, muayene1: null, muayene2: null, sigorta1: null, sigorta2: null,
  kasko1: null, kasko2: null, egzoz1: null, egzoz2: null, abone: true, aktivasyon: bugun(), hizmetBitis: birYilSonra(),
  durumAciklama: '', aboneligiUygula: null, pts: false, fms: false, motorBlokaj: false, kullanicilar: [],
})

const formdan = (k: YoneticiAracKaydi): Form => ({ ...k, kayit: k, aboneligiUygula: null, kullanicilar: k.kullanicilar.map(u => u.id) })

/** Yönetim → Araç Yönetimi (eski admins/aracYonetimi.asp): tüm araçlar, cihaz/SIM bilgisi, abonelik ve kullanıcı ataması. */
export default function YoneticiAraclar() {
  const kullanici = useKullanici()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const yetki = (kod: string) => kullanici.yoneticiYetkileri.includes(kod)
  const [araclar, setAraclar] = useState<YoneticiAracSatiri[]>([])
  const [kullanicilar, setKullanicilar] = useState<YoneticiKullaniciOzeti[]>([])
  const [ikonlar, setIkonlar] = useState<{ no: number; ad: string }[]>([])
  const [suzgec, setSuzgec] = useState('')
  const [ara, setAra] = useState('')
  const [kAra, setKAra] = useState('')
  const [form, setForm] = useState<Form | null>(null)
  const [mesaj, setMesaj] = useState<Mesaj>(null)
  const [mesgul, setMesgul] = useState(false)
  const seciliId = Number(params.get('arac')) || null

  const listeyiYukle = () => api.yoneticiAraclari(suzgec ? Number(suzgec) : null).then(setAraclar).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  useEffect(() => { listeyiYukle() }, [suzgec]) // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    api.yoneticiKullanicilari().then(setKullanicilar).catch(() => { /* atama listesi boş kalır */ })
    api.aracIkonlari().then(setIkonlar).catch(() => { /* ikon seçimi boş kalır */ })
  }, [])
  useEffect(() => {
    if (!seciliId) return
    setForm(null)
    api.yoneticiAraci(seciliId).then(k => setForm(formdan(k))).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  }, [seciliId])

  const liste = useMemo(() => {
    const q = ara.trim().toLocaleUpperCase('tr-TR')
    if (!q) return araclar
    return araclar.filter(a => [a.plaka, a.cihazId, a.gsm, a.imei, String(a.id)].some(x => x?.toLocaleUpperCase('tr-TR').includes(q)))
  }, [araclar, ara])

  const kListe = useMemo(() => {
    const q = kAra.trim().toLocaleUpperCase('tr-TR')
    return q ? kullanicilar.filter(k => (k.kullaniciAdi + ' ' + (k.firma ?? '')).toLocaleUpperCase('tr-TR').includes(q)) : kullanicilar
  }, [kullanicilar, kAra])

  const alan = <K extends keyof Form>(ad: K, deger: Form[K]) => setForm(f => (f ? { ...f, [ad]: deger } : f))

  const kaydet = async (e: FormEvent) => {
    e.preventDefault()
    if (!form) return
    if (!form.id && form.motorBlokaj && !confirm('Motor blokaj donanımı işaretli. Kullanıcı motoru uzaktan kilitleyebilecek. Devam edilsin mi?')) return
    setMesgul(true); setMesaj(null)
    try {
      const { id, kayit: _k, ...istek } = form
      const r = await api.yoneticiAracKaydet(id, istek)
      setMesaj({ tur: 'ok', metin: r.mesaj })
      await listeyiYukle()
      const yeniId = id ?? r.id
      if (yeniId) { setParams({ arac: String(yeniId) }); setForm(formdan(await api.yoneticiAraci(yeniId))) }
    } catch (err) {
      setMesaj({ tur: 'hata', metin: err instanceof Error ? err.message : 'Kaydedilemedi.' })
    } finally { setMesgul(false) }
  }

  const sil = async () => {
    if (!form?.id || !confirm(`${form.plaka || form.cihazId} araç kaydı silinecek. Kullanıcı atamaları ve bildirim ayarları da silinir. Onaylıyor musunuz?`)) return
    try {
      const r = await api.yoneticiAracSil(form.id)
      setMesaj({ tur: 'ok', metin: r.mesaj }); setForm(null); setParams({}); listeyiYukle()
    } catch (e) { setMesaj({ tur: 'hata', metin: (e as Error).message }) }
  }

  const kullaniciOlarakGir = async (id: number, ad: string) => {
    if (!confirm(`${ad} hesabına geçilecek. Yaptığınız işlemler o kullanıcının hesabında olur. Devam edilsin mi?`)) return
    try {
      auth.vekilGir((await api.kullaniciOlarakGir(id)).token)
      navigate('/', { replace: true }); location.reload()
    } catch (e) { setMesaj({ tur: 'hata', metin: (e as Error).message }) }
  }

  const duzenlenebilir = form ? (form.id ? yetki('CD') : yetki('CE')) : false
  const atananlar = form ? kullanicilar.filter(k => form.kullanicilar.includes(k.id)) : []

  return (
    <div className="gecmis-sayfa">
      <aside className="gecmis-form yonetim-liste">
        <h3>Araçlar <small className="soluk">{liste.length}</small></h3>
        {yetki('CE') && (
          <button className="ikincil-dugme tam" onClick={() => { setMesaj(null); setParams({}); setForm(bosForm()) }}><Plus size={15} />Yeni araç</button>
        )}
        <select className="secim" value={suzgec} onChange={e => setSuzgec(e.target.value)}>
          <option value="">Tüm araçlar</option>
          <option value="-9">Stoktaki cihazlar (kullanıcısız)</option>
          {kullanicilar.filter(k => k.ana).map(k => <option key={k.id} value={k.id}>{k.firma ? `${k.firma} · ` : ''}{k.kullaniciAdi}</option>)}
        </select>
        <label className="arama-kutu"><Search size={15} /><input placeholder="Plaka, cihaz ID, GSM, IMEI" value={ara} onChange={e => setAra(e.target.value)} /></label>
        <ul className="islem-liste uzun">
          {liste.map(a => (
            <li key={a.id} className={form?.id === a.id ? 'secili' : ''} onClick={() => { setMesaj(null); setParams({ arac: String(a.id) }) }}
              title={a.abone ? undefined : 'Abone değil (kullanıcılar görmez)'}>
              <CarFront size={16} className={a.abone ? undefined : 'soluk'} />
              <span className={a.abone ? undefined : 'soluk'}>{a.plaka ?? '-'}</span>
              <small>{a.cihazId}</small>
            </li>
          ))}
          {!liste.length && <li className="bos">Araç bulunamadı.</li>}
        </ul>
      </aside>

      <section className="gecmis-icerik yonetim-icerik">
        <div className="yonetim-form">
          <h2><CarFront size={20} />{form?.id ? (form.plaka || form.cihazId) : form ? 'Yeni araç' : 'Araç yönetimi'}</h2>
          {mesaj && <div className={mesaj.tur === 'ok' ? 'bilgi-kutu' : 'uyari-kutu'}>{mesaj.metin}</div>}
          {!form && <div className="yapim kucuk"><CarFront size={36} /><p>{seciliId ? 'Yükleniyor…' : 'Soldan bir araç seçin ya da yeni araç ekleyin.'}</p></div>}
          {form && (
            <form onSubmit={kaydet}>
              <fieldset disabled={!duzenlenebilir}>
                <legend>Cihaz</legend>
                <div className="izgara-4">
                  {form.id && <Salt baslik="Kayıt no" deger={String(form.id)} />}
                  <label className="alan"><span>Cihaz ID {form.id ? '' : '*'}</span>
                    <input className="secim" value={form.cihazId} required={!form.id} readOnly={!!form.id} disabled={!!form.id} maxLength={64}
                      title={form.id ? 'Cihaz değişimi "Araç bilgisi taşı" ile yapılır.' : undefined} onChange={e => alan('cihazId', e.target.value.trim())} />
                  </label>
                  <Girdi baslik="GSM (SIM) no" deger={form.gsm} uz={24} onDegis={v => alan('gsm', v)} />
                  <Girdi baslik="IMEI" deger={form.imei} uz={64} onDegis={v => alan('imei', v)} />
                  <Girdi baslik="DVR adresi" deger={form.dvrAdresi} uz={120} onDegis={v => alan('dvrAdresi', v)} />
                  {form.id && <Salt baslik="Cihaz tipi" deger={form.kayit?.cihazTipi ?? null} />}
                  {form.kayit && <Salt baslik="İlk sinyal" deger={form.kayit.ilkSinyal ? tamZaman(form.kayit.ilkSinyal) : null} />}
                  {form.kayit && <Salt baslik="Son sinyal" deger={form.kayit.sonSinyal ? tamZaman(form.kayit.sonSinyal) : null} />}
                </div>
                <label className="onay-satir">
                  <input type="checkbox" checked={form.motorBlokaj} onChange={e => alan('motorBlokaj', e.target.checked)} />
                  Motor blokaj donanımı takılı (kullanıcı motoru kilitleyebilir)
                </label>
              </fieldset>

              <fieldset disabled={!duzenlenebilir}>
                <legend>Araç</legend>
                <div className="izgara-4">
                  <Girdi baslik="Plaka *" deger={form.plaka} uz={150} zorunlu onDegis={v => alan('plaka', v)} />
                  <Girdi baslik="Araç sahibi" deger={form.aracSahibi} uz={150} onDegis={v => alan('aracSahibi', v)} />
                  <Girdi baslik="Araç cinsi" deger={form.aracCinsi} uz={64} onDegis={v => alan('aracCinsi', v)} />
                  <Girdi baslik="Araç markası" deger={form.aracMarkasi} uz={64} onDegis={v => alan('aracMarkasi', v)} />
                  <Girdi baslik="Araç tipi" deger={form.aracTipi} uz={64} onDegis={v => alan('aracTipi', v)} />
                  <Girdi baslik="Sürücü" deger={form.surucu} uz={150} onDegis={v => alan('surucu', v)} />
                  <Girdi baslik="Açıklama" deger={form.aciklama} uz={150} onDegis={v => alan('aciklama', v)} />
                </div>
                <div className="alan"><span>Haritadaki ikon</span>
                  <div className="ikon-izgara genis">
                    {ikonlar.map(i => (
                      <button type="button" key={i.no} title={i.ad} className={form.ikon === i.no ? 'secili' : ''} onClick={() => alan('ikon', i.no)}>
                        <AracRozeti no={i.no} boyut={34} />
                      </button>
                    ))}
                  </div>
                </div>
                <table className="belge-tablo">
                  <thead><tr><th /><th>Başlangıç</th><th>Bitiş</th></tr></thead>
                  <tbody>
                    {BELGELER.map(b => (
                      <tr key={b.ad}>
                        <th>{b.ad}</th>
                        <td><input className="secim" type="date" value={form[b.b] ?? ''} onChange={e => alan(b.b, e.target.value || null)} /></td>
                        <td><input className="secim" type="date" value={form[b.s] ?? ''} onChange={e => alan(b.s, e.target.value || null)} /></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </fieldset>

              <fieldset disabled={!duzenlenebilir || !yetki('CA')}>
                <legend>Abonelik{yetki('CA') ? '' : ' (yetkiniz yok, değiştirilemez)'}</legend>
                <div className="izgara-4">
                  <label className="alan"><span>Aktivasyon başlangıcı</span>
                    <input className="secim" type="date" value={form.aktivasyon ?? ''} onChange={e => alan('aktivasyon', e.target.value || null)} />
                  </label>
                  <label className="alan"><span>Hizmet bitişi</span>
                    <input className="secim" type="date" value={form.hizmetBitis ?? ''} onChange={e => alan('hizmetBitis', e.target.value || null)} />
                  </label>
                  <Girdi baslik="Durum açıklaması" deger={form.durumAciklama} uz={200} onDegis={v => alan('durumAciklama', v)} />
                </div>
                <label className="onay-satir">
                  <input type="checkbox" checked={form.abone} onChange={e => alan('abone', e.target.checked)} />
                  Abone (işaret kaldırılırsa araç kullanıcıların listesinden çıkar)
                </label>
                {atananlar.length > 0 && (
                  <label className="onay-satir">
                    <input type="checkbox" checked={form.aboneligiUygula != null}
                      onChange={e => alan('aboneligiUygula', e.target.checked ? (atananlar.find(k => k.ana) ?? atananlar[0]).id : null)} />
                    Hizmet tarihlerini şu kullanıcının tüm araçlarına uygula:
                    <select className="secim kisa" value={form.aboneligiUygula ?? ''} disabled={form.aboneligiUygula == null}
                      onChange={e => alan('aboneligiUygula', Number(e.target.value))}>
                      {atananlar.map(k => <option key={k.id} value={k.id}>{k.kullaniciAdi}</option>)}
                    </select>
                  </label>
                )}
              </fieldset>

              {yetki('PRO') && (
                <fieldset disabled={!duzenlenebilir}>
                  <legend>Ek modüller</legend>
                  <div className="izgara-4">
                    <label className="onay-satir"><input type="checkbox" checked={form.pts} onChange={e => alan('pts', e.target.checked)} />PTS</label>
                    <label className="onay-satir"><input type="checkbox" checked={form.fms} onChange={e => alan('fms', e.target.checked)} />FMS (gider yönetimi)</label>
                  </div>
                </fieldset>
              )}

              <fieldset disabled={!duzenlenebilir || !yetki('CK')}>
                <legend>Aracı görebilen kullanıcılar ({form.kullanicilar.length}){yetki('CK') ? '' : ' (atama yetkiniz yok)'}</legend>
                <div className="grup-arac-ust">
                  <label className="arama-kutu"><Search size={15} /><input placeholder="Kullanıcı / firma ara" value={kAra} onChange={e => setKAra(e.target.value)} /></label>
                </div>
                <div className="grup-araclar">
                  {kListe.map(k => (
                    <label key={k.id} className="onay-satir" title={k.ana ? 'Ana hesap' : 'Alt kullanıcı'}>
                      <input type="checkbox" checked={form.kullanicilar.includes(k.id)} onChange={e =>
                        alan('kullanicilar', e.target.checked ? [...form.kullanicilar, k.id] : form.kullanicilar.filter(x => x !== k.id))} />
                      <span className={k.aktif ? undefined : 'soluk'}>{k.firma ? `${k.firma} · ` : ''}{k.kullaniciAdi}{k.ana ? ' *' : ''}</span>
                    </label>
                  ))}
                </div>
                <p className="kucuk-not">* ana hesap. Alt kullanıcılar ana hesabın araçlarından seçilir; buradan da atanabilir.</p>
              </fieldset>

              <div className="grup-arac-ust">
                {duzenlenebilir && <button className="ana-dugme genislik-oto" disabled={mesgul}>{mesgul ? <span className="donen" /> : <><Save size={16} />{form.id ? 'Değişiklikleri kaydet' : 'Aracı kaydet'}</>}</button>}
                {form.id && yetki('CS') && <button type="button" className="ikincil-dugme tehlike" onClick={sil}><Trash2 size={15} />Aracı sil</button>}
                {form.kayit?.kullanicilar.filter(k => k.ana).map(k => (
                  <button key={k.id} type="button" className="ikincil-dugme" onClick={() => kullaniciOlarakGir(k.id, k.kullaniciAdi)}>
                    <LogIn size={15} />{k.kullaniciAdi} olarak giriş
                  </button>
                ))}
              </div>
            </form>
          )}
          {form?.id && yetki('CC') && (
            <TasimaPaneli kaynak={form} onTasindi={async (hedef, m) => {
              setMesaj({ tur: 'ok', metin: m }); await listeyiYukle(); setParams({ arac: String(hedef) })
            }} onHata={m => setMesaj({ tur: 'hata', metin: m })} />
          )}
        </div>
      </section>
    </div>
  )
}

function Salt({ baslik, deger }: { baslik: string; deger: string | null }) {
  return <label className="alan"><span>{baslik}</span><input className="secim" value={deger ?? ''} readOnly disabled /></label>
}

function Girdi({ baslik, deger, uz, zorunlu, onDegis }: { baslik: string; deger: string | null; uz: number; zorunlu?: boolean; onDegis: (v: string) => void }) {
  return (
    <label className="alan"><span>{baslik}</span>
      <input className="secim" value={deger ?? ''} maxLength={uz} required={zorunlu} onChange={e => onDegis(e.target.value)} />
    </label>
  )
}

/** Araç bilgisi taşı (eski aracTasi.asp): cihaz değişiminde bu kaydın araç bilgileri ve kullanıcıları stoktaki yeni cihaz kaydına. */
function TasimaPaneli({ kaynak, onTasindi, onHata }: { kaynak: Form; onTasindi: (hedef: number, mesaj: string) => void; onHata: (m: string) => void }) {
  const [stok, setStok] = useState<YoneticiAracSatiri[] | null>(null)
  const [hedef, setHedef] = useState('')
  const [gsm, setGsm] = useState(false)
  const [stogaAl, setStogaAl] = useState(true)
  const [mesgul, setMesgul] = useState(false)

  const ac = () => { if (!stok) api.yoneticiAraclari(-9).then(setStok).catch(e => onHata(e.message)) }

  const tasi = async () => {
    const h = stok?.find(a => a.id === Number(hedef))
    if (!h) return
    if (!confirm(`${kaynak.plaka || kaynak.cihazId} kaydının araç bilgileri, abonelik ve kullanıcı atamaları ${h.cihazId} cihaz kaydına taşınacak.`
      + (stogaAl ? ' Bu kayıt stoğa alınacak (kullanıcılar artık görmez).' : '') + ' Onaylıyor musunuz?')) return
    setMesgul(true)
    try { const r = await api.yoneticiAracTasi(kaynak.id!, { hedefId: h.id, gsm, eskiyiStogaAl: stogaAl }); onTasindi(h.id, r.mesaj) }
    catch (e) { onHata((e as Error).message) } finally { setMesgul(false) }
  }

  return (
    <details className="tasima" onToggle={e => (e.currentTarget.open ? ac() : undefined)}>
      <summary><ArrowRightLeft size={15} />Araç bilgisini başka cihaza taşı (cihaz değişimi)</summary>
      <p className="kucuk-not">Plaka, araç bilgileri, belge tarihleri, abonelik ve kullanıcı/grup atamaları seçilen stok kaydına kopyalanır. Cihaz ID'leri ve cihaza bağlı alarm/komut ayarları değişmez; eski konum geçmişi bu kayıtta kalır.</p>
      <div className="grup-arac-ust">
        <select className="secim" value={hedef} onChange={e => setHedef(e.target.value)}>
          <option value="">{stok ? `Hedef cihaz (stokta ${stok.length})` : 'Yükleniyor…'}</option>
          {stok?.filter(a => a.id !== kaynak.id).map(a => <option key={a.id} value={a.id}>{a.cihazId}{a.plaka ? ` · ${a.plaka}` : ''} (no {a.id})</option>)}
        </select>
        <label className="onay-satir"><input type="checkbox" checked={gsm} onChange={e => setGsm(e.target.checked)} />SIM kart da taşındı (GSM no kopyalansın)</label>
        <label className="onay-satir"><input type="checkbox" checked={stogaAl} onChange={e => setStogaAl(e.target.checked)} />Bu kaydı stoğa al</label>
        <button type="button" className="ikincil-dugme" disabled={!hedef || mesgul} onClick={tasi}><ArrowRightLeft size={15} />Taşı</button>
      </div>
    </details>
  )
}
