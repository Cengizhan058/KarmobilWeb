// Araç ikonları (clients.ICON → icons.ICONNO): kuşbakışı çizimler, ön taraf yukarıda (haritada SKYON kadar döndürülür).
// Kaporta currentColor (durum rengi), camlar koyu, kontur beyaz. Numaralar icons tablosuyla aynı sırada.

const CAM = '#1d2633'
const LASTIK = '#20262f'
const kontur = 'stroke="#fff" stroke-width="1.4" stroke-linejoin="round"'
const parlak = (d: string) => `<path d="${d}" fill="#fff" opacity=".22"/>`
const lastik = (x: number, y: number, w = 2.2, h = 4.6) => `<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="1" fill="${LASTIK}"/>`

type Cizim = { svg: string; donmez?: boolean }

const CIZIMLER: Record<number, Cizim> = {
  // 1 binek
  1: {
    svg: lastik(8.2, 6.5) + lastik(21.6, 6.5) + lastik(8.2, 20.5) + lastik(21.6, 20.5)
      + `<rect x="9.5" y="2.5" width="13" height="27" rx="5" fill="currentColor" ${kontur}/>`
      + `<path d="M11.4 11.2c3-1.6 6.2-1.6 9.2 0l-1 3.6h-7.2z" fill="${CAM}"/>`
      + `<path d="M12.3 22.2h7.4l.9 2.6c-2.9 1.3-6.3 1.3-9.2 0z" fill="${CAM}"/>`
      + `<path d="M11 15.4l1.2.6v5.4l-1.2.6zM21 15.4l-1.2.6v5.4l1.2.6z" fill="${CAM}" opacity=".85"/>`
      + parlak('M12.6 15.3h6.8v6.4h-6.8z')
      + `<rect x="7.4" y="11.6" width="2.4" height="1.6" rx=".7" fill="currentColor" ${kontur.replace('1.4', '.8')}/><rect x="22.2" y="11.6" width="2.4" height="1.6" rx=".7" fill="currentColor" ${kontur.replace('1.4', '.8')}/>`
      + `<rect x="11.3" y="3.4" width="2.6" height="1.3" rx=".6" fill="#fff6c2"/><rect x="18.1" y="3.4" width="2.6" height="1.3" rx=".6" fill="#fff6c2"/>`
      + `<rect x="11.3" y="27.4" width="2.4" height="1.1" rx=".5" fill="#ff5a4e"/><rect x="18.3" y="27.4" width="2.4" height="1.1" rx=".5" fill="#ff5a4e"/>`,
  },
  // 2 kamyon
  2: {
    svg: lastik(8.4, 5) + lastik(21.4, 5) + lastik(8, 19.5) + lastik(21.8, 19.5) + lastik(8, 24.6) + lastik(21.8, 24.6)
      + `<rect x="10" y="1.8" width="12" height="8.6" rx="2.6" fill="currentColor" ${kontur}/>`
      + `<path d="M11.4 4.6c2.9-1 6.3-1 9.2 0l-.6 2.6h-8z" fill="${CAM}"/>`
      + `<rect x="9.4" y="11.4" width="13.2" height="18.8" rx="1.4" fill="currentColor" ${kontur}/>`
      + `<path d="M11.2 14h9.6M11.2 17.4h9.6M11.2 20.8h9.6M11.2 24.2h9.6M11.2 27.6h9.6" stroke="#000" stroke-opacity=".18" stroke-width="1"/>`
      + parlak('M10.4 12.4h3v16.8h-3z'),
  },
  // 3 otobüs
  3: {
    svg: lastik(8.4, 5.5) + lastik(21.4, 5.5) + lastik(8.4, 22) + lastik(21.4, 22)
      + `<rect x="9.6" y="1.6" width="12.8" height="28.8" rx="3" fill="currentColor" ${kontur}/>`
      + `<path d="M11 4.2c3.2-1.2 6.8-1.2 10 0l-.5 2.8h-9z" fill="${CAM}"/>`
      + `<path d="M10.6 9h1.3v18.6h-1.3zM20.1 9h1.3v18.6h-1.3z" fill="${CAM}" opacity=".85"/>`
      + `<rect x="13.6" y="10.5" width="4.8" height="3.6" rx=".8" fill="#fff" opacity=".35"/><rect x="13.6" y="20" width="4.8" height="3.6" rx=".8" fill="#fff" opacity=".35"/>`
      + `<rect x="11.6" y="28.4" width="8.8" height="1" rx=".5" fill="${CAM}" opacity=".7"/>`,
  },
  // 4 genel: navigasyon oku
  4: {
    svg: `<path d="M16 2.5l9.5 24.2c.3.8-.6 1.6-1.4 1.1L16 23l-8.1 4.8c-.8.5-1.7-.3-1.4-1.1z" fill="currentColor" ${kontur.replace('1.4', '1.8')}/>`
      + parlak('M16 5.5v16.3l-6.6 4z'),
  },
  // 5 iş makinesi (kepçe yükleyici)
  5: {
    svg: `<rect x="7.4" y="7.6" width="3.4" height="6" rx="1.2" fill="${LASTIK}"/><rect x="21.2" y="7.6" width="3.4" height="6" rx="1.2" fill="${LASTIK}"/>`
      + `<rect x="7.4" y="20.4" width="3.4" height="6" rx="1.2" fill="${LASTIK}"/><rect x="21.2" y="20.4" width="3.4" height="6" rx="1.2" fill="${LASTIK}"/>`
      + `<path d="M12.5 5.5v3M19.5 5.5v3" stroke="#6b7480" stroke-width="1.6" stroke-linecap="round"/>`
      + `<path d="M7 2h18l-1 4.2H8z" fill="#9aa3ad" ${kontur.replace('1.4', '1')}/>`
      + `<rect x="10.4" y="7.4" width="11.2" height="21.6" rx="2" fill="currentColor" ${kontur}/>`
      + `<rect x="11.8" y="11.4" width="8.4" height="7.4" rx="1.2" fill="${CAM}"/><rect x="12.8" y="12.4" width="6.4" height="2" rx=".6" fill="#fff" opacity=".25"/>`
      + `<path d="M12.2 22h7.6M12.2 24.4h7.6M12.2 26.8h7.6" stroke="#000" stroke-opacity=".2" stroke-width="1"/>`,
  },
  // 6 tekne
  6: {
    svg: `<path d="M16 1.8c4.6 4.2 7 9.6 7 15.6v10.2c0 1-.8 1.8-1.8 1.8H10.8c-1 0-1.8-.8-1.8-1.8V17.4c0-6 2.4-11.4 7-15.6z" fill="currentColor" ${kontur}/>`
      + `<path d="M16 5.2c3 3.2 4.6 7.2 4.6 12v9H11.4v-9c0-4.8 1.6-8.8 4.6-12z" fill="#fff" opacity=".28"/>`
      + `<rect x="12.6" y="14.6" width="6.8" height="7.6" rx="1.6" fill="${CAM}"/><rect x="13.6" y="15.6" width="4.8" height="1.8" rx=".6" fill="#fff" opacity=".3"/>`,
  },
  // 7 motosiklet
  7: {
    svg: `<rect x="14.2" y="2.4" width="3.6" height="7" rx="1.8" fill="${LASTIK}"/><rect x="14.2" y="22.6" width="3.6" height="7" rx="1.8" fill="${LASTIK}"/>`
      + `<path d="M9.5 9.6h13" stroke="${LASTIK}" stroke-width="1.8" stroke-linecap="round"/>`
      + `<path d="M13 8.6c0-1 1.2-1.6 3-1.6s3 .6 3 1.6l.6 8.4-1 7.4h-5.2l-1-7.4z" fill="currentColor" ${kontur}/>`
      + `<circle cx="16" cy="15.6" r="3.2" fill="${CAM}" stroke="#fff" stroke-width="1"/>`
      + parlak('M14.4 9.4h3.2v2.4h-3.2z'),
  },
  // 8 kişi (konum iğnesi): döndürülmez
  8: {
    donmez: true,
    svg: `<path d="M16 2c-5.3 0-9.2 4-9.2 9.1 0 6.6 9.2 18.4 9.2 18.4s9.2-11.8 9.2-18.4C25.2 6 21.3 2 16 2z" fill="currentColor" ${kontur.replace('1.4', '1.8')}/>`
      + `<circle cx="16" cy="9.4" r="2.6" fill="#fff"/><path d="M11.8 16.4c.6-2.4 2.3-3.6 4.2-3.6s3.6 1.2 4.2 3.6z" fill="#fff"/>`,
  },
}

export const IKON_SAYISI = Object.keys(CIZIMLER).length

const cizim = (no: number) => CIZIMLER[no] ?? CIZIMLER[1]

/** Bu ikon gidiş yönüne döndürülür mü (iğne döndürülmez). */
export const yoneDoner = (no: number) => !cizim(no).donmez

/** İkon numarasının SVG'si; tanımsız numara 1 (binek) olur. Kaporta rengi currentColor'dan gelir. */
export function aracSimgesiSvg(no: number, boyut: number, yon = 0): string {
  const c = cizim(no)
  const don = !c.donmez && yon ? ` style="transform:rotate(${yon}deg)"` : ''
  return `<svg viewBox="0 0 32 32" width="${boyut}" height="${boyut}" aria-hidden="true"${don}>${c.svg}</svg>`
}
