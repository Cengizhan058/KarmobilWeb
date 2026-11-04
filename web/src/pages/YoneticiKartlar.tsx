import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { BadgeCheck, Plus, Save, Search, Trash2, Users } from 'lucide-react'
import { api, type YoneticiKart, type YoneticiKullaniciOzeti } from '../api/client.ts'

type Form = { id: number | null; kartNo: string; adSoyad: string; ehliyetNo: string; gsmNo: string }
const bos: Form = { id: null, kartNo: '', adSoyad: '', ehliyetNo: '', gsmNo: '' }

/** Yönetim → RF-ID Kart Yönetimi (eski admins/suruculer.asp): kullanıcı adına sürücü kartı tanımlama. */
export default function YoneticiKartlar() {
  const [kullanicilar, setKullanicilar] = useState<YoneticiKullaniciOzeti[]>([])
  const [ara, setAra] = useState('')
  const [kullanici, setKullanici] = useState<YoneticiKullaniciOzeti | null>(null)
  const [kartlar, setKartlar] = useState<YoneticiKart[] | null>(null)
  const [form, setForm] = useState<Form | null>(null)
  const [mesaj, setMesaj] = useState<{ tur: 'ok' | 'hata'; metin: string } | null>(null)
  const [mesgul, setMesgul] = useState(false)

  useEffect(() => { api.yoneticiKullanicilari().then(setKullanicilar).catch(e => setMesaj({ tur: 'hata', metin: e.message })) }, [])
  const yukle = (k: YoneticiKullaniciOzeti) => api.yoneticiKartlari(k.id).then(setKartlar).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  useEffect(() => { setKartlar(null); setForm(null); if (kullanici) yukle(kullanici) }, [kullanici]) // eslint-disable-line react-hooks/exhaustive-deps

  const liste = useMemo(() => {
    const q = ara.trim().toLocaleUpperCase('tr-TR')
    return q ? kullanicilar.filter(k => `${k.kullaniciAdi} ${k.firma ?? ''}`.toLocaleUpperCase('tr-TR').includes(q)) : kullanicilar
  }, [kullanicilar, ara])

  const kaydet = async (e: FormEvent) => {
    e.preventDefault()
    if (!form || !kullanici) return
    setMesgul(true); setMesaj(null)
    try {
      const r = await api.yoneticiKartKaydet(form.id, { kullaniciId: kullanici.id, kartNo: form.kartNo, adSoyad: form.adSoyad, ehliyetNo: form.ehliyetNo, gsmNo: form.gsmNo })
      setMesaj({ tur: 'ok', metin: r.mesaj }); setForm(null); await yukle(kullanici)
    } catch (err) { setMesaj({ tur: 'hata', metin: (err as Error).message }) } finally { setMesgul(false) }
  }

  const sil = async (k: YoneticiKart) => {
    if (!kullanici || !confirm(`${k.kartNo} kartı silinecek. Onaylıyor musunuz?`)) return
    try { setMesaj({ tur: 'ok', metin: (await api.yoneticiKartSil(k.id)).mesaj }); setForm(null); await yukle(kullanici) }
    catch (err) { setMesaj({ tur: 'hata', metin: (err as Error).message }) }
  }

  const alan = (ad: keyof Form) => (e: React.ChangeEvent<HTMLInputElement>) => setForm(f => (f ? { ...f, [ad]: e.target.value } : f))

  return (
    <div className="gecmis-sayfa">
      <aside className="gecmis-form yonetim-liste">
        <h3>Kullanıcılar</h3>
        <label className="arama-kutu"><Search size={15} /><input placeholder="Kullanıcı / firma ara" value={ara} onChange={e => setAra(e.target.value)} /></label>
        <ul className="islem-liste uzun">
          {liste.map(k => (
            <li key={k.id} className={kullanici?.id === k.id ? 'secili' : ''} onClick={() => { setMesaj(null); setKullanici(k) }}>
              <Users size={16} /><span className={k.aktif ? undefined : 'soluk'}>{k.firma ? `${k.firma} · ` : ''}{k.kullaniciAdi}</span>
            </li>
          ))}
        </ul>
      </aside>
      <section className="gecmis-icerik yonetim-icerik">
        <div className="yonetim-form">
          <h2><BadgeCheck size={20} />RF-ID kartları{kullanici ? ` · ${kullanici.kullaniciAdi}` : ''}</h2>
          {mesaj && <div className={mesaj.tur === 'ok' ? 'bilgi-kutu' : 'uyari-kutu'}>{mesaj.metin}</div>}
          {!kullanici && <div className="yapim kucuk"><BadgeCheck size={36} /><p>Soldan bir kullanıcı seçin.</p></div>}
          {kullanici && (
            <>
              <div className="grup-arac-ust"><button className="ikincil-dugme" onClick={() => setForm({ ...bos })}><Plus size={15} />Yeni kart</button></div>
              {kartlar && kartlar.length === 0 && <div className="bilgi-kutu">Bu kullanıcıda tanımlı kart yok.</div>}
              {kartlar && kartlar.length > 0 && (
                <table className="tablo">
                  <thead><tr><th>Kart no</th><th>Ad soyad</th><th>Ehliyet no</th><th>GSM</th><th /></tr></thead>
                  <tbody>
                    {kartlar.map(k => (
                      <tr key={k.id} className={form?.id === k.id ? 'secili' : undefined} style={{ cursor: 'pointer' }}
                        onClick={() => setForm({ id: k.id, kartNo: k.kartNo, adSoyad: k.adSoyad ?? '', ehliyetNo: k.ehliyetNo ?? '', gsmNo: k.gsmNo ?? '' })}>
                        <td>{k.kartNo}</td><td>{k.adSoyad ?? ''}</td><td>{k.ehliyetNo ?? ''}</td><td>{k.gsmNo ?? ''}</td>
                        <td><button className="ikincil-dugme" title="Sil" onClick={e => { e.stopPropagation(); sil(k) }}><Trash2 size={14} /></button></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
              {form && (
                <form onSubmit={kaydet}>
                  <fieldset>
                    <legend>{form.id ? 'Kartı düzenle' : 'Yeni kart'}</legend>
                    <div className="izgara-4">
                      <label className="alan"><span>Kart no *</span><input className="secim" required minLength={2} maxLength={30} value={form.kartNo} onChange={alan('kartNo')} /></label>
                      <label className="alan"><span>Ad soyad</span><input className="secim" maxLength={120} value={form.adSoyad} onChange={alan('adSoyad')} /></label>
                      <label className="alan"><span>Ehliyet no</span><input className="secim" maxLength={120} value={form.ehliyetNo} onChange={alan('ehliyetNo')} /></label>
                      <label className="alan"><span>GSM</span><input className="secim" maxLength={30} value={form.gsmNo} onChange={alan('gsmNo')} /></label>
                    </div>
                  </fieldset>
                  <button className="ana-dugme genislik-oto" disabled={mesgul}>{mesgul ? <span className="donen" /> : <><Save size={16} />Kaydet</>}</button>
                </form>
              )}
            </>
          )}
        </div>
      </section>
    </div>
  )
}
