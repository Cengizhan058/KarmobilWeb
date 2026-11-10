import { useEffect, useMemo, useState } from 'react'
import { Marker, Popup, useMap } from 'react-leaflet'
import L from 'leaflet'
import Supercluster from 'supercluster'
import type { AracKonum } from '../api/client.ts'
import { DURUMLAR } from '../lib/arac.ts'
import { useHaritaSimgesi, type HaritaSimgesi } from '../lib/haritaSimgesi.ts'
import { aracSimgesiSvg, yoneDoner } from '../lib/aracSimgeleri.ts'
import AracRozeti from './AracRozeti.tsx'

type Props = {
  araclar: AracKonum[]
  grupla: boolean
  /** 0 plaka, 1 cihaz ID, 2 sürücü, 3 hız (users.GORUNUM) */
  etiket: number
  seciliId: number | null
  onSec: (a: AracKonum) => void
}

const kacis = (s: string) => s.replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]!))

function etiketMetni(a: AracKonum, etiket: number): string {
  switch (etiket) {
    case 1: return a.cihazId
    case 2: return a.surucu ?? a.plaka
    case 3: return `${Math.round(a.hiz)} km/s`
    default: return a.plaka
  }
}

// Kuşbakışı aracın önü küçük boyutta seçilmiyor: aracın dışında, gidiş yönünde bir ok çizilir.
function gidisOku(yon: number, boyut: number, renk: string, soluk: boolean) {
  const b = boyut + 28
  const m = b / 2
  return `<div class="yon-ok${soluk ? ' soluk' : ''}" style="width:${b}px;height:${b}px;transform:translate(-50%,-50%) rotate(${yon}deg)">`
    + `<svg viewBox="0 0 ${b} ${b}" width="${b}" height="${b}"><path d="M${m} 1 L${m + 9} 13 L${m} 9.5 L${m - 9} 13 Z" fill="${renk}" stroke="#fff" stroke-width="1.5" stroke-linejoin="round"/></svg></div>`
}

const yonOku = (yon: number, boyut: number, renk: string) =>
  `<svg viewBox="0 0 24 24" width="${boyut}" height="${boyut}" style="transform:rotate(${yon}deg)"><path d="M12 2 L20 21 L12 16 L4 21 Z" fill="${renk}"/></svg>`

function aracIkonu(a: AracKonum, secili: boolean, etiket: number, simge: HaritaSimgesi) {
  const renk = DURUMLAR[a.durum].renk
  const hareketli = a.durum === 'Hareketli'
  let daire: string
  if (simge === 'arac') {
    // Kuşbakışı araç: kaporta durum renginde, son gidiş yönüne (SKYON) dönük.
    const boyut = secili ? 42 : 36
    const ok = yoneDoner(a.ikon) ? gidisOku(a.yon, boyut, renk, !hareketli) : ''
    daire = `${ok}<div class="isaret-arac" style="color:${renk}">${aracSimgesiSvg(a.ikon, boyut, a.yon)}</div>`
  } else {
    // Hareketli araçta yön oku, diğerlerinde nokta.
    daire = `<div class="isaret-daire" style="background:${renk}">${hareketli ? yonOku(a.yon, 16, '#fff') : '<span class="ic-nokta"></span>'}</div>`
  }
  return L.divIcon({
    className: 'arac-isaret' + (secili ? ' secili' : ''),
    html: `${daire}<div class="isaret-plaka">${kacis(etiketMetni(a, etiket))}</div>`,
    iconSize: [0, 0],
    iconAnchor: [0, 0],
  })
}

function kumeIkonu(sayi: number) {
  const boyut = sayi < 10 ? 36 : sayi < 50 ? 44 : 52
  return L.divIcon({
    className: 'kume-isaret',
    html: `<div style="width:${boyut}px;height:${boyut}px;margin:-${boyut / 2}px 0 0 -${boyut / 2}px">${sayi}</div>`,
    iconSize: [0, 0],
  })
}

type Nokta = Supercluster.PointFeature<{ id: number }>

// Ekranda bu kadar yakın araçların işaretleri / plakaları üst üste biner; tıklayınca hangisi olduğu sorulur.
const CAKISMA_X = 60
const CAKISMA_Y = 34
// Kümeleme bu yakınlaşmaya kadar; daha da yakınlaşınca açılmayan küme aynı yerdeki araçlardır, liste açılır.
const KUME_AZAMI_ZOOM = 16

type Secim = { lat: number; lon: number; araclar: AracKonum[] }

export default function AracKatmani({ araclar, grupla, etiket, seciliId, onSec }: Props) {
  const map = useMap()
  const simge = useHaritaSimgesi()
  const [gorus, setGorus] = useState(0)
  const [secim, setSecim] = useState<Secim | null>(null)

  // Harita kaydırılınca/yakınlaşınca kümeler yeniden hesaplansın.
  useEffect(() => {
    const yenile = () => setGorus(n => n + 1)
    const kapat = () => setSecim(null)
    map.on('moveend', yenile)
    map.on('zoomstart', kapat)
    return () => { map.off('moveend', yenile); map.off('zoomstart', kapat) }
  }, [map])

  // Tıklanan araçla ekranda çakışan diğer araçlar (seçili araç dahil, görünen hepsi).
  const tikla = (a: AracKonum) => {
    const p = map.latLngToContainerPoint([a.lat!, a.lon!])
    const yakin = araclar.filter(x => {
      const q = map.latLngToContainerPoint([x.lat!, x.lon!])
      return Math.abs(q.x - p.x) < CAKISMA_X && Math.abs(q.y - p.y) < CAKISMA_Y
    })
    if (yakin.length > 1) setSecim({ lat: a.lat!, lon: a.lon!, araclar: yakin })
    else onSec(a)
  }

  const listeyiSec = (a: AracKonum) => { setSecim(null); onSec(a) }

  const tekTek = (list: AracKonum[]) => list.map(a => (
    <Marker
      key={a.id}
      position={[a.lat!, a.lon!]}
      icon={aracIkonu(a, a.id === seciliId, etiket, simge)}
      zIndexOffset={a.id === seciliId ? 1000 : 0}
      eventHandlers={{ click: () => tikla(a) }}
    />
  ))

  // Seçili araç kümeye girmez; her zaman ayrı ve vurgulu çizilir.
  const kumelenecek = useMemo(() => araclar.filter(a => a.id !== seciliId), [araclar, seciliId])
  const indeks = useMemo(() => {
    if (!grupla) return null
    const s = new Supercluster<{ id: number }>({ radius: 60, maxZoom: KUME_AZAMI_ZOOM })
    s.load(kumelenecek.map<Nokta>(a => ({
      type: 'Feature',
      properties: { id: a.id },
      geometry: { type: 'Point', coordinates: [a.lon!, a.lat!] },
    })))
    return s
  }, [grupla, kumelenecek])

  const secimListesi = secim && (
    <Popup position={[secim.lat, secim.lon]} className="arac-popup" autoPanPaddingTopLeft={[20, 90]} eventHandlers={{ remove: () => setSecim(null) }}>
      <div className="arac-secim">
        <div className="arac-secim-baslik">{secim.araclar.length} araç — seçin</div>
        {[...secim.araclar].sort((x, y) => x.plaka.localeCompare(y.plaka, 'tr')).map(x => (
          <button key={x.id} type="button" className={x.id === seciliId ? 'secili' : ''} onClick={() => listeyiSec(x)}>
            <AracRozeti no={x.ikon} renk={DURUMLAR[x.durum].renk} boyut={22} />
            <span className="plaka">{x.plaka}</span>
            <span className="durum" style={{ color: DURUMLAR[x.durum].renk }}>{DURUMLAR[x.durum].ad}</span>
          </button>
        ))}
      </div>
    </Popup>
  )

  if (!indeks) return <>{tekTek(araclar)}{secimListesi}</>

  void gorus
  const b = map.getBounds()
  const parcalar = indeks.getClusters([b.getWest(), b.getSouth(), b.getEast(), b.getNorth()], Math.round(map.getZoom()))
  const aracMap = new Map(kumelenecek.map(a => [a.id, a]))
  const secili = araclar.find(a => a.id === seciliId)

  return (
    <>
      {parcalar.map(p => {
        const [lon, lat] = p.geometry.coordinates
        if ('cluster' in p.properties && p.properties.cluster) {
          const kumeId = p.properties.cluster_id as number
          const sayi = p.properties.point_count as number
          return (
            <Marker
              key={`k${kumeId}`}
              position={[lat, lon]}
              icon={kumeIkonu(sayi)}
              eventHandlers={{ click: () => {
                const hedef = indeks.getClusterExpansionZoom(kumeId)
                if (hedef <= KUME_AZAMI_ZOOM) { map.flyTo([lat, lon], hedef, { duration: .5 }); return }
                const ic = indeks.getLeaves(kumeId, Infinity).map(f => aracMap.get(f.properties.id)).filter((x): x is AracKonum => !!x)
                setSecim({ lat, lon, araclar: ic })
              } }}
            />
          )
        }
        const a = aracMap.get((p.properties as { id: number }).id)
        return a ? tekTek([a]) : null
      })}
      {secili && tekTek([secili])}
      {secimListesi}
    </>
  )
}
