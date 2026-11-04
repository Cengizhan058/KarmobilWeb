import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { useParams } from 'react-router-dom'
import { FileSpreadsheet, FileText, Search } from 'lucide-react'
import { api, type YoneticiKullaniciOzeti, type YoneticiRaporTanimi } from '../api/client.ts'
import { csvIndir } from '../lib/disaAktar.ts'

type Kolon = YoneticiRaporTanimi['kolonlar'][number]

const tam = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'short', timeStyle: 'medium' })
const gun = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'short' })
const bugun = () => new Date().toISOString().slice(0, 10)

function hucre(v: unknown, k: Kolon): string {
  if (v == null || v === '') return ''
  switch (k.tur) {
    case 'tarih': return tam.format(new Date(String(v)))
    case 'gun': return gun.format(new Date(String(v)))
    case 'sayi': return Number(v).toLocaleString('tr-TR', { maximumFractionDigits: 2 })
    default: return String(v)
  }
}

let tanimOnbellek: Promise<YoneticiRaporTanimi[]> | null = null
const tanimlar = () => (tanimOnbellek ??= api.yoneticiRaporlari().catch(e => { tanimOnbellek = null; throw e }))

/** Yönetim → Raporlar (eski admins/ salt okunur raporları): /yonetici/rapor/{kod}. */
export default function YoneticiRapor() {
  const { kod = '' } = useParams()
  const [tanim, setTanim] = useState<YoneticiRaporTanimi | null | undefined>(undefined)
  const [kullanicilar, setKullanicilar] = useState<YoneticiKullaniciOzeti[]>([])
  const [degerler, setDegerler] = useState<Record<string, string>>({})
  const [satirlar, setSatirlar] = useState<Record<string, unknown>[] | null>(null)
  const [hata, setHata] = useState<string | null>(null)
  const [yukleniyor, setYukleniyor] = useState(false)
  const [filtre, setFiltre] = useState('')

  useEffect(() => { api.yoneticiKullanicilari().then(setKullanicilar).catch(() => { /* kullanıcı seçimi boş */ }) }, [])

  useEffect(() => {
    setTanim(undefined); setSatirlar(null); setHata(null); setFiltre('')
    tanimlar().then(l => {
      const t = l.find(x => x.kod === kod) ?? null
      setTanim(t)
      if (!t) return
      const ilk = Object.fromEntries(t.parametreler.map(p => [p.ad, p.tur === 'tarih' ? bugun() : p.varsayilan ?? '']))
      setDegerler(ilk)
      // Varsayılan değerlerle (tarihli raporlarda bugün) hemen çalışır.
      calistir(t, ilk)
    }).catch(e => setHata(e.message))
  }, [kod]) // eslint-disable-line react-hooks/exhaustive-deps

  const calistir = async (t: YoneticiRaporTanimi, d: Record<string, string>) => {
    setYukleniyor(true); setHata(null)
    try { setSatirlar((await api.yoneticiRapor(t.kod, new URLSearchParams(d))).satirlar) }
    catch (e) { setHata((e as Error).message); setSatirlar(null) }
    finally { setYukleniyor(false) }
  }

  const gorunen = useMemo(() => {
    const q = filtre.trim().toLocaleUpperCase('tr-TR')
    if (!satirlar || !q || !tanim) return satirlar ?? []
    return satirlar.filter(s => tanim.kolonlar.some(k => hucre(s[k.ad], k).toLocaleUpperCase('tr-TR').includes(q)))
  }, [satirlar, filtre, tanim])

  if (tanim === null) return <div className="tek-sayfa"><div className="uyari-kutu">Rapor bulunamadı.</div></div>
  if (!tanim) return <div className="tek-sayfa">{hata ? <div className="uyari-kutu">{hata}</div> : <div className="yapim kucuk"><span className="donen" /></div>}</div>

  const gonder = (e: FormEvent) => { e.preventDefault(); calistir(tanim, degerler) }

  return (
    <div className="tek-sayfa">
      <div className="islem-baslik">
        <h2><FileText size={20} />{tanim.baslik}</h2>
        <div className="grup-arac-ust">
          <label className="arama-kutu dar"><Search size={15} /><input placeholder="Sonuçta ara" value={filtre} onChange={e => setFiltre(e.target.value)} /></label>
          {gorunen.length > 0 && (
            <button className="ikincil-dugme" onClick={() => csvIndir(`${tanim.kod}.csv`, tanim.kolonlar.map(k => k.baslik), gorunen.map(s => tanim.kolonlar.map(k => hucre(s[k.ad], k))))}>
              <FileSpreadsheet size={15} />Excel
            </button>
          )}
        </div>
      </div>
      <p className="kucuk-not">{tanim.aciklama}</p>
      {tanim.parametreler.length > 0 && (
        <form className="grup-arac-ust" onSubmit={gonder}>
          {tanim.parametreler.map(p => (
            <label key={p.ad} className="alan"><span>{p.baslik}</span>
              {p.tur === 'tarih' && <input className="secim" type="date" required value={degerler[p.ad] ?? ''} onChange={e => setDegerler({ ...degerler, [p.ad]: e.target.value })} />}
              {p.tur === 'secim' && (
                <select className="secim" value={degerler[p.ad] ?? ''} onChange={e => setDegerler({ ...degerler, [p.ad]: e.target.value })}>
                  {p.secenekler?.map(s => <option key={s.deger} value={s.deger}>{s.ad}</option>)}
                </select>
              )}
              {p.tur === 'kullanici' && (
                <select className="secim" value={degerler[p.ad] ?? ''} onChange={e => setDegerler({ ...degerler, [p.ad]: e.target.value })}>
                  <option value="">Tümü</option>
                  {kullanicilar.map(k => <option key={k.id} value={k.id}>{k.firma ? `${k.firma} · ` : ''}{k.kullaniciAdi}</option>)}
                </select>
              )}
            </label>
          ))}
          <button className="ana-dugme genislik-oto" disabled={yukleniyor}>{yukleniyor ? <span className="donen" /> : 'Listele'}</button>
        </form>
      )}
      {hata && <div className="uyari-kutu">{hata}</div>}
      {yukleniyor && !satirlar && <div className="yapim kucuk"><span className="donen" /></div>}
      {satirlar && <p className="kucuk-not">{gorunen.length} kayıt{gorunen.length !== satirlar.length ? ` (${satirlar.length} içinden)` : ''}</p>}
      {satirlar && satirlar.length === 0 && <div className="bilgi-kutu">Kayıt bulunamadı.</div>}
      {gorunen.length > 0 && (
        <table className="tablo">
          <thead><tr>{tanim.kolonlar.map(k => <th key={k.ad}>{k.baslik}</th>)}</tr></thead>
          <tbody>
            {gorunen.map((s, i) => (
              <tr key={i}>{tanim.kolonlar.map(k => <td key={k.ad} className={k.tur === 'sayi' ? 'sag' : undefined}>{hucre(s[k.ad], k)}</td>)}</tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  )
}
