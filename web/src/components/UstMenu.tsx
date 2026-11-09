import { useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { Check, ChevronDown, LogOut, Menu, UserCog, X } from 'lucide-react'
import { api, auth, type GorunumAyari, type OturumKullanici } from '../api/client.ts'
import { gorunurMenu, type MenuMaddesi } from '../lib/menu.ts'
import { haritaSimgesiAyarla, SIMGELER, useHaritaSimgesi } from '../lib/haritaSimgesi.ts'
import TemaSecici from './TemaSecici.tsx'
import { MESAJ_OLAYI } from '../pages/Mesajlar.tsx'

const ETIKETLER = ['Plaka', 'Cihaz ID', 'Sürücü', 'Hız']

export default function UstMenu({ kullanici, onGorunum }: { kullanici: OturumKullanici; onGorunum: (a: GorunumAyari) => void }) {
  const navigate = useNavigate()
  const [acikId, setAcikId] = useState<string | null>(null)
  // Telefonda menü soldan açılan çekmecede (CSS 768px altında üst menüyü gizler).
  const [cekmece, setCekmece] = useState(false)
  const cubuk = useRef<HTMLElement>(null)
  const menu = gorunurMenu(kullanici)
  const simge = useHaritaSimgesi()
  // Okunmamış mesaj sayısı (eski site konum yenilemesinde MESAJSAY ile alıyordu): açılışta, 5 dakikada bir ve mesaj okununca.
  const [okunmamis, setOkunmamis] = useState(0)
  useEffect(() => {
    const al = () => api.okunmamisMesaj().then(r => setOkunmamis(r.sayi)).catch(() => { /* rozet gösterilmez */ })
    al()
    const t = setInterval(al, 300_000)
    window.addEventListener(MESAJ_OLAYI, al)
    return () => { clearInterval(t); window.removeEventListener(MESAJ_OLAYI, al) }
  }, [])

  useEffect(() => {
    if (!acikId) return
    const kapat = (e: MouseEvent) => {
      if (cubuk.current && !cubuk.current.contains(e.target as Node)) setAcikId(null)
    }
    document.addEventListener('mousedown', kapat)
    return () => document.removeEventListener('mousedown', kapat)
  }, [acikId])

  const git = (m: MenuMaddesi) => {
    setAcikId(null)
    setCekmece(false)
    // Raporlar genel rapor sayfasında açılır (/rapor/report_park); taşınmamışsa sayfa bunu söyler.
    navigate(m.yol ?? (m.id.startsWith('report_') ? `/rapor/${m.id}` : `/yapim/${m.id}?ad=${encodeURIComponent(m.ad)}`))
  }

  const cikis = () => {
    auth.cikis()
    navigate('/giris', { replace: true })
  }

  // Kullanıcı olarak girişten dönüş: saklı yönetici jetonu geri yüklenir, sayfa yönetici oturumuyla yeniden açılır.
  const yoneticiyeDon = () => {
    location.assign(auth.yoneticiyeDon() ? '/yonetici/araclar' : '/giris')
  }

  // ADI_SOYADI çoğu kayıtta boş ya da "-"; o durumda kullanıcı adı gösterilir.
  const adSoyad = kullanici.adSoyad?.trim()
  const ad = adSoyad && adSoyad !== '-' ? adSoyad : kullanici.kullaniciAdi
  const basHarf = ad.slice(0, 2).toLocaleUpperCase('tr-TR')

  return (
    <header className={'ust-cubuk' + (cekmece ? ' cekmece-acik' : '')} ref={cubuk}>
      <button className="ikon-dugme menu-ac" title="Menü" onClick={() => setCekmece(c => !c)}>
        {cekmece ? <X size={22} /> : <Menu size={22} />}
      </button>
      {cekmece && <div className="cekmece-ort" onClick={() => setCekmece(false)} />}
      <div className="ust-logo" onClick={() => { setCekmece(false); navigate('/') }}>
        <img src="/logo.gif" alt="Karmobil" />
      </div>

      <nav className="ust-menu">
        {menu.map(m => {
          const Ikon = m.ikon
          const acik = acikId === m.id
          return (
            <div key={m.id} className="menu-grup">
              <button
                className={'menu-dugme' + (acik ? ' acik' : '') + (m.alt?.length ? '' : ' tekil')}
                title={m.alt?.length ? undefined : m.ad}
                onClick={() => (m.alt?.length ? setAcikId(acik ? null : m.id) : git(m))}
                onMouseEnter={() => acikId && m.alt?.length && setAcikId(m.id)}
              >
                <Ikon size={17} />
                <span>{m.ad}</span>
                {m.id === 'mesajlar' && okunmamis > 0 && <span className="menu-rozet" title={`${okunmamis} okunmamış mesaj`}>{okunmamis}</span>}
                {m.alt?.length ? <ChevronDown size={14} className="menu-ok" /> : null}
              </button>
              {acik && m.alt && (
                <div className="alt-menu">
                  {m.alt.map(a => {
                    const AltIkon = a.ikon
                    if (a.ayar === 'etiket') return (
                      <div key={a.id} className="alt-grup">
                        <div className="alt-grup-baslik"><AltIkon size={16} />{a.ad}</div>
                        {ETIKETLER.map((e, i) => (
                          <button key={e} className="alt-madde secenek" onClick={() => onGorunum({ etiket: i })}>
                            <span className={'radyo' + (kullanici.etiket === i ? ' secili' : '')} />{e}
                          </button>
                        ))}
                      </div>
                    )
                    if (a.ayar === 'simge') return (
                      <div key={a.id} className="alt-grup">
                        <div className="alt-grup-baslik"><AltIkon size={16} />{a.ad}</div>
                        {SIMGELER.map(s => (
                          <button key={s.deger} className="alt-madde secenek" onClick={() => haritaSimgesiAyarla(s.deger)}>
                            <span className={'radyo' + (simge === s.deger ? ' secili' : '')} />{s.ad}
                          </button>
                        ))}
                      </div>
                    )
                    if (a.ayar === 'grupla' || a.ayar === 'arizali') {
                      const deger = a.ayar === 'grupla' ? kullanici.araclariGrupla : kullanici.arizalilariGizle
                      return (
                        <button key={a.id} className="alt-madde" onClick={() => onGorunum(a.ayar === 'grupla' ? { araclariGrupla: !deger } : { arizalilariGizle: !deger })}>
                          <span className={'onay' + (deger ? ' secili' : '')}>{deger && <Check size={12} />}</span>
                          <span>{a.ad}</span>
                        </button>
                      )
                    }
                    return (
                      <button key={a.id} className="alt-madde" onClick={() => git(a)}>
                        <AltIkon size={16} />
                        <span>{a.ad}</span>
                      </button>
                    )
                  })}
                </div>
              )}
            </div>
          )
        })}
      </nav>

      <div className="ust-kullanici">
        {kullanici.vekilYonetici && (
          <button className="vekil-serit" title={`${kullanici.vekilYonetici} olarak yönetici paneline döner`} onClick={yoneticiyeDon}>
            <UserCog size={15} /><span>{kullanici.kullaniciAdi} hesabındasınız · Yöneticiye dön</span>
          </button>
        )}
        <TemaSecici />
        <span className="avatar">{basHarf}</span>
        <span className="kullanici-ad">
          <strong>{ad}</strong>
          <small>{kullanici.seviye === 'a' ? 'Yönetici' : 'Kullanıcı'}</small>
        </span>
        <button className="ikon-dugme cikis" title="Çıkış yap" onClick={cikis}>
          <LogOut size={18} />
        </button>
      </div>
    </header>
  )
}
