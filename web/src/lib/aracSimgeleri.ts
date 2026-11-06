// Araç ikonları (clients.ICON → icons.ICONNO). Eski sitenin b-N.png resimlerinin yerine 32x32 SVG çizimler:
// gövde beyaz, camlar currentColor (kullanıldığı yerin rengi), lastikler koyu. Numaralar icons tablosuyla aynı sırada.

const teker = (cx: number, cy: number, r = 2.9) =>
  `<circle cx="${cx}" cy="${cy}" r="${r}" fill="#26303f" stroke="#fff" stroke-width="1.3"/><circle cx="${cx}" cy="${cy}" r="${r * 0.34}" fill="#fff"/>`
const cam = (d: string) => `<path d="${d}" fill="currentColor" opacity=".55"/>`

const CIZIMLER: Record<number, string> = {
  // 1 binek
  1: `<path d="M4.5 19.6c0-1.4.9-2.6 2.3-3l2.9-.8 2.9-3.8c.7-.9 1.7-1.4 2.8-1.4h5.2c1 0 2 .5 2.6 1.3l2.8 3.8 1.5.4c1.4.4 2.4 1.6 2.4 3v2.4c0 .8-.7 1.5-1.5 1.5H6c-.8 0-1.5-.7-1.5-1.5z" fill="#fff"/>`
    + cam('M12.4 16.4l2-2.7c.3-.4.8-.7 1.3-.7h2.1v3.4zM19.3 13h2c.5 0 1 .2 1.3.6l2 2.8h-5.3z')
    + `<rect x="5.5" y="18.2" width="2.2" height="1.3" rx=".6" fill="#ffd34d"/>` + teker(10.5, 23.5) + teker(21.8, 23.5),
  // 2 kamyon
  2: `<rect x="3" y="8.5" width="16.5" height="12.5" rx="1.6" fill="#fff"/>`
    + `<rect x="5" y="11" width="12.5" height="1.5" rx=".75" fill="currentColor" opacity=".3"/><rect x="5" y="14" width="12.5" height="1.5" rx=".75" fill="currentColor" opacity=".3"/>`
    + `<path d="M20.5 11.5h4.4c.6 0 1.2.3 1.5.8l2.3 3.7c.2.3.3.6.3 1V21h-8.5z" fill="#fff"/>`
    + cam('M22.2 13.3h2.5l1.9 3.1h-4.4z') + `<rect x="3" y="20.5" width="26" height="2.2" rx="1.1" fill="#fff"/>`
    + teker(8, 23.2) + teker(13.5, 23.2) + teker(24.2, 23.2),
  // 3 otobüs
  3: `<rect x="3" y="8.5" width="26" height="14" rx="2.6" fill="#fff"/>`
    + cam('M5.3 11h4.4v4.6H5.3zM10.9 11h4.4v4.6h-4.4zM16.5 11h4.4v4.6h-4.4z')
    + cam('M22.2 11h3.4c.6 0 1.1.4 1.2 1l.6 5.6h-5.2z')
    + `<rect x="5.3" y="17.5" width="15.6" height="1.2" rx=".6" fill="currentColor" opacity=".25"/>`
    + teker(9, 22.8) + teker(23, 22.8),
  // 4 genel (cihaz / takip noktası)
  4: `<circle cx="16" cy="16" r="11" fill="none" stroke="#fff" stroke-width="1.6" opacity=".55"/>`
    + `<circle cx="16" cy="16" r="7.5" fill="#fff"/><circle cx="16" cy="16" r="3.4" fill="currentColor"/>`,
  // 5 iş makinesi (kepçe yükleyici)
  5: `<path d="M9.5 8h5.8c.5 0 .9.3 1 .8l1.3 5.2H9.5z" fill="#fff"/>` + cam('M11 9.6h3.6l.9 3.2H11z')
    + `<rect x="7" y="14" width="15.5" height="6.2" rx="1.2" fill="#fff"/><rect x="4" y="15" width="3.6" height="4.2" rx="1" fill="#fff"/>`
    + `<path d="M21.5 15.2l4.3-3.4 1.3 1.6-3.9 3.1v3.2h-1.7z" fill="#fff"/><path d="M24.3 18.6h4.9l-.6 4.6h-5.7z" fill="#fff"/>`
    + teker(10.5, 22.3, 3.3) + teker(19.3, 22.3, 3.3),
  // 6 tekne
  6: `<path d="M14.8 6.5L7.2 18.3h7.6z" fill="#fff"/><path d="M16.6 9.2l6.3 9.1h-6.3z" fill="#fff" opacity=".85"/>`
    + `<rect x="15" y="6" width="1.4" height="13.8" rx=".7" fill="#fff"/>`
    + `<path d="M4.5 19.8h23l-3.3 4.3c-.4.5-1 .8-1.6.8H9.4c-.6 0-1.2-.3-1.6-.8z" fill="#fff"/>`
    + `<path d="M5 27.6c1.5 0 1.5-1 3-1s1.5 1 3 1 1.5-1 3-1 1.5 1 3 1 1.5-1 3-1 1.5 1 3 1 1.5-1 3-1" fill="none" stroke="#fff" stroke-width="1.3" stroke-linecap="round" opacity=".6"/>`,
  // 7 motosiklet
  7: `<circle cx="8.5" cy="21" r="4" fill="none" stroke="#fff" stroke-width="2.3"/><circle cx="23.5" cy="21" r="4" fill="none" stroke="#fff" stroke-width="2.3"/>`
    + `<path d="M8.5 21l4.6-5.6h6.6l3.8 5.6" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>`
    + `<path d="M11.6 13.2h6.8l2.2 2.6h-10.3z" fill="#fff"/><rect x="13.6" y="16.3" width="5" height="4.2" rx="1" fill="#fff"/>`
    + `<path d="M20.4 15.3l1.6-4.6h2.8" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>`,
  // 8 konum iğnesi (kişi / genel)
  8: `<path d="M16 5.5c-4.1 0-7.2 3.1-7.2 7.1 0 5.2 7.2 12 7.2 12s7.2-6.8 7.2-12c0-4-3.1-7.1-7.2-7.1z" fill="#fff"/>`
    + `<circle cx="16" cy="12.6" r="2.9" fill="currentColor"/><ellipse cx="16" cy="26.5" rx="4.5" ry="1.2" fill="#fff" opacity=".45"/>`,
}

export const IKON_SAYISI = Object.keys(CIZIMLER).length

/** İkon numarasının SVG'si; tanımsız numara 1 (binek) olur. Renk currentColor'dan gelir. */
export function aracSimgesiSvg(no: number, boyut: number): string {
  const govde = CIZIMLER[no] ?? CIZIMLER[1]
  return `<svg viewBox="0 0 32 32" width="${boyut}" height="${boyut}" aria-hidden="true">${govde}</svg>`
}

/** Durum renginde rozet (seçim ekranları ve harita için ortak görünüm). */
export function rozetArkaPlani(renk: string): string {
  return `linear-gradient(150deg, color-mix(in srgb, ${renk} 62%, #fff), ${renk} 55%, color-mix(in srgb, ${renk} 80%, #000))`
}
