import { useEffect, useState } from 'react'
import { Save, ShieldCheck, UserCog } from 'lucide-react'
import { api } from '../api/client.ts'
import { useKullanici } from '../components/Duzen.tsx'

type Veri = Awaited<ReturnType<typeof api.yoneticiYetkileri>>

/** Yönetim → Yönetici Yetkileri (eski admins/AdminAyar.asp): yönetici hesaplarının panel yetki kodları (users.ADMINRIGHTS). */
export default function YoneticiYetkiler() {
  const ben = useKullanici()
  const [veri, setVeri] = useState<Veri | null>(null)
  const [seciliId, setSeciliId] = useState<number | null>(null)
  const [yetkiler, setYetkiler] = useState<Set<string>>(new Set())
  const [mesaj, setMesaj] = useState<{ tur: 'ok' | 'hata'; metin: string } | null>(null)
  const [mesgul, setMesgul] = useState(false)

  const yukle = () => api.yoneticiYetkileri().then(setVeri).catch(e => setMesaj({ tur: 'hata', metin: e.message }))
  useEffect(() => { yukle() }, [])

  const sec = (id: number) => {
    setSeciliId(id); setMesaj(null)
    setYetkiler(new Set(veri?.yoneticiler.find(y => y.id === id)?.yetkiler ?? []))
  }

  const kaydet = async () => {
    if (!seciliId) return
    setMesgul(true); setMesaj(null)
    try {
      setMesaj({ tur: 'ok', metin: (await api.yoneticiYetkiKaydet(seciliId, [...yetkiler])).mesaj })
      await yukle()
      if (seciliId === ben.id) location.reload()
    } catch (e) { setMesaj({ tur: 'hata', metin: (e as Error).message }) } finally { setMesgul(false) }
  }

  const gruplar = veri ? [...new Set(veri.kodlar.map(k => k.grup))] : []
  const secili = veri?.yoneticiler.find(y => y.id === seciliId)

  return (
    <div className="gecmis-sayfa">
      <aside className="gecmis-form yonetim-liste">
        <h3>Yöneticiler</h3>
        <ul className="islem-liste uzun">
          {veri?.yoneticiler.map(y => (
            <li key={y.id} className={seciliId === y.id ? 'secili' : ''} onClick={() => sec(y.id)}>
              <UserCog size={16} /><span>{y.kullaniciAdi}</span><small>{y.yetkiler.length} yetki</small>
            </li>
          ))}
        </ul>
        <p className="kucuk-not">Yeni yönetici hesabı veritabanından açılır (USERLEVEL 'a'); burada yalnız yetkileri düzenlenir.</p>
      </aside>
      <section className="gecmis-icerik yonetim-icerik">
        <div className="yonetim-form">
          <h2><ShieldCheck size={20} />Yönetici yetkileri{secili ? ` · ${secili.kullaniciAdi}` : ''}</h2>
          {mesaj && <div className={mesaj.tur === 'ok' ? 'bilgi-kutu' : 'uyari-kutu'}>{mesaj.metin}</div>}
          {!secili && <div className="yapim kucuk"><ShieldCheck size={36} /><p>Soldan bir yönetici seçin.</p></div>}
          {secili && veri && (
            <>
              {gruplar.map(g => (
                <fieldset key={g}>
                  <legend>{g}</legend>
                  <div className="izgara-4">
                    {veri.kodlar.filter(k => k.grup === g).map(k => {
                      const kilitli = k.kod === 'YY' && secili.id === ben.id
                      return (
                        <label key={k.kod} className="onay-satir" title={kilitli ? 'Kendi hesabınızdan bu izni kaldıramazsınız.' : k.kod}>
                          <input type="checkbox" disabled={kilitli} checked={yetkiler.has(k.kod)} onChange={e => {
                            const y = new Set(yetkiler); if (e.target.checked) y.add(k.kod); else y.delete(k.kod); setYetkiler(y)
                          }} />{k.baslik}
                        </label>
                      )
                    })}
                  </div>
                </fieldset>
              ))}
              <button className="ana-dugme genislik-oto" disabled={mesgul} onClick={kaydet}>{mesgul ? <span className="donen" /> : <><Save size={16} />Kaydet</>}</button>
            </>
          )}
        </div>
      </section>
    </div>
  )
}
