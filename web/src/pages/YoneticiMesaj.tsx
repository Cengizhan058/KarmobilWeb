import { useEffect, useState, type FormEvent } from 'react'
import { Send } from 'lucide-react'
import { api, type YoneticiKullaniciOzeti } from '../api/client.ts'

/** Yönetim → Mesaj Gönder (eski admins/messaging.asp): kullanıcının Mesajlar ekranına düşer. */
export default function YoneticiMesaj() {
  const [kullanicilar, setKullanicilar] = useState<YoneticiKullaniciOzeti[]>([])
  const [kime, setKime] = useState('')
  const [herkese, setHerkese] = useState(false)
  const [baslik, setBaslik] = useState('')
  const [metin, setMetin] = useState('')
  const [mesaj, setMesaj] = useState<{ tur: 'ok' | 'hata'; metin: string } | null>(null)
  const [mesgul, setMesgul] = useState(false)

  useEffect(() => { api.yoneticiKullanicilari().then(setKullanicilar).catch(e => setMesaj({ tur: 'hata', metin: e.message })) }, [])

  const gonder = async (e: FormEvent) => {
    e.preventDefault()
    const hedef = herkese ? `tüm aktif kullanıcılara (${kullanicilar.filter(k => k.aktif).length})` : kullanicilar.find(k => k.id === Number(kime))?.kullaniciAdi
    if (!confirm(`Mesaj ${hedef} gönderilecek. Onaylıyor musunuz?`)) return
    setMesgul(true); setMesaj(null)
    try {
      const r = await api.yoneticiMesajGonder({ kime: herkese ? null : Number(kime), herkese, baslik, mesaj: metin })
      setMesaj({ tur: 'ok', metin: r.mesaj }); setBaslik(''); setMetin('')
    } catch (err) { setMesaj({ tur: 'hata', metin: (err as Error).message }) } finally { setMesgul(false) }
  }

  return (
    <div className="tek-sayfa">
      <div className="islem-baslik"><h2><Send size={20} />Mesaj gönder</h2></div>
      <p className="kucuk-not">Mesaj kullanıcının Mesajlar ekranına düşer; menüde okunmamış mesaj sayısı görünür.</p>
      {mesaj && <div className={mesaj.tur === 'ok' ? 'bilgi-kutu' : 'uyari-kutu'}>{mesaj.metin}</div>}
      <form className="yonetim-form" onSubmit={gonder}>
        <fieldset>
          <div className="izgara-4">
            <label className="alan"><span>Alıcı</span>
              <select className="secim" required={!herkese} disabled={herkese} value={kime} onChange={e => setKime(e.target.value)}>
                <option value="">Seçiniz</option>
                {kullanicilar.filter(k => k.aktif).map(k => <option key={k.id} value={k.id}>{k.firma ? `${k.firma} · ` : ''}{k.kullaniciAdi}</option>)}
              </select>
            </label>
            <label className="onay-satir"><input type="checkbox" checked={herkese} onChange={e => setHerkese(e.target.checked)} />Tüm aktif kullanıcılara</label>
          </div>
          <label className="alan"><span>Başlık *</span><input className="secim" required maxLength={200} value={baslik} onChange={e => setBaslik(e.target.value)} /></label>
          <label className="alan"><span>Mesaj *</span><textarea className="secim" required rows={6} maxLength={4000} value={metin} onChange={e => setMetin(e.target.value)} /></label>
        </fieldset>
        <button className="ana-dugme genislik-oto" disabled={mesgul}>{mesgul ? <span className="donen" /> : <><Send size={16} />Gönder</>}</button>
      </form>
    </div>
  )
}
