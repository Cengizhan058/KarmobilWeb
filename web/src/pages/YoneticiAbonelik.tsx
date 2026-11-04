import { useEffect, useMemo, useState } from 'react'
import { CalendarDays, Save, Search } from 'lucide-react'
import { api, type YoneticiAracSatiri, type YoneticiKullaniciOzeti } from '../api/client.ts'
import { useKullanici } from '../components/Duzen.tsx'

const gun = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'short' })
const bugun = () => new Date().toISOString().slice(0, 10)
const birYilSonra = () => { const d = new Date(); d.setFullYear(d.getFullYear() + 1); return d.toISOString().slice(0, 10) }

/** Yönetim → Toplu Abonelik İşlemleri (eski admins/abonelik_islemleri.asp): seçilen araçlara abone durumu ve hizmet tarihleri. */
export default function YoneticiAbonelik() {
  const kullanici = useKullanici()
  const [kullanicilar, setKullanicilar] = useState<YoneticiKullaniciOzeti[]>([])
  const [araclar, setAraclar] = useState<YoneticiAracSatiri[]>([])
  const [suzgec, setSuzgec] = useState('')
  const [ara, setAra] = useState('')
  const [secili, setSecili] = useState<Set<number>>(new Set())
  const [abone, setAbone] = useState(true)
  const [aktivasyon, setAktivasyon] = useState(bugun)
  const [bitis, setBitis] = useState(birYilSonra)
  const [mesaj, setMesaj] = useState<{ tur: 'ok' | 'hata'; metin: string } | null>(null)
  const [mesgul, setMesgul] = useState(false)

  const yukle = () => api.yoneticiAraclari(suzgec ? Number(suzgec) : null).then(setAraclar).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  useEffect(() => { api.yoneticiKullanicilari().then(setKullanicilar).catch(() => { /* filtre boş */ }) }, [])
  useEffect(() => { setSecili(new Set()); yukle() }, [suzgec]) // eslint-disable-line react-hooks/exhaustive-deps

  const liste = useMemo(() => {
    const q = ara.trim().toLocaleUpperCase('tr-TR')
    return q ? araclar.filter(a => `${a.plaka ?? ''} ${a.cihazId}`.toLocaleUpperCase('tr-TR').includes(q)) : araclar
  }, [araclar, ara])

  if (!kullanici.yoneticiYetkileri.includes('CA')) return <div className="tek-sayfa"><div className="uyari-kutu">Abonelik işlemleri yetkiniz yok.</div></div>

  const kaydet = async () => {
    if (!secili.size || !confirm(`${secili.size} aracın abonelik bilgileri değiştirilecek${abone ? '' : ' ve araçlar abonelikten çıkarılacak (kullanıcılar görmez)'}. Onaylıyor musunuz?`)) return
    setMesgul(true); setMesaj(null)
    try {
      setMesaj({ tur: 'ok', metin: (await api.topluAbonelik({ araclar: [...secili], abone, aktivasyon, hizmetBitis: bitis })).mesaj })
      await yukle()
    } catch (e) { setMesaj({ tur: 'hata', metin: (e as Error).message }) } finally { setMesgul(false) }
  }

  const degistir = (id: number, acik: boolean) => { const y = new Set(secili); if (acik) y.add(id); else y.delete(id); setSecili(y) }

  return (
    <div className="tek-sayfa">
      <div className="islem-baslik"><h2><CalendarDays size={20} />Toplu abonelik işlemleri</h2></div>
      {mesaj && <div className={mesaj.tur === 'ok' ? 'bilgi-kutu' : 'uyari-kutu'}>{mesaj.metin}</div>}
      <div className="grup-arac-ust">
        <label className="alan"><span>Aktivasyon başlangıcı</span><input className="secim" type="date" value={aktivasyon} onChange={e => setAktivasyon(e.target.value)} /></label>
        <label className="alan"><span>Hizmet bitişi</span><input className="secim" type="date" value={bitis} onChange={e => setBitis(e.target.value)} /></label>
        <label className="onay-satir"><input type="checkbox" checked={abone} onChange={e => setAbone(e.target.checked)} />Abone</label>
        <button className="ana-dugme genislik-oto" disabled={mesgul || !secili.size || !aktivasyon || !bitis} onClick={kaydet}>
          {mesgul ? <span className="donen" /> : <><Save size={16} />{secili.size} araca uygula</>}
        </button>
      </div>
      <div className="grup-arac-ust">
        <select className="secim" style={{ maxWidth: 320 }} value={suzgec} onChange={e => setSuzgec(e.target.value)}>
          <option value="">Tüm araçlar</option>
          {kullanicilar.filter(k => k.ana).map(k => <option key={k.id} value={k.id}>{k.firma ? `${k.firma} · ` : ''}{k.kullaniciAdi}</option>)}
        </select>
        <label className="arama-kutu"><Search size={15} /><input placeholder="Plaka / cihaz ID ara" value={ara} onChange={e => setAra(e.target.value)} /></label>
        <button type="button" className="ikincil-dugme" onClick={() => setSecili(new Set([...secili, ...liste.map(a => a.id)]))}>Tümünü seç</button>
        <button type="button" className="ikincil-dugme" onClick={() => setSecili(new Set())}>Temizle</button>
      </div>
      <table className="tablo">
        <thead><tr><th /><th>Plaka</th><th>Cihaz ID</th><th>Abone</th><th>Hizmet bitişi</th><th>Kullanıcı</th></tr></thead>
        <tbody>
          {liste.map(a => {
            const gecmis = a.hizmetBitis && new Date(a.hizmetBitis) < new Date()
            return (
              <tr key={a.id} onClick={() => degistir(a.id, !secili.has(a.id))} style={{ cursor: 'pointer' }}>
                <td><input type="checkbox" checked={secili.has(a.id)} onClick={e => e.stopPropagation()} onChange={e => degistir(a.id, e.target.checked)} /></td>
                <td>{a.plaka ?? '-'}</td>
                <td>{a.cihazId}</td>
                <td>{a.abone ? 'Evet' : 'Hayır'}</td>
                <td className={gecmis ? 'uyari-metin' : undefined}>{a.hizmetBitis ? gun.format(new Date(a.hizmetBitis)) : '-'}{gecmis ? ' (geçmiş)' : ''}</td>
                <td>{a.kullaniciSayisi}</td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
