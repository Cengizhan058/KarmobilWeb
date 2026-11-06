import { aracSimgesiSvg, rozetArkaPlani } from '../lib/aracSimgeleri.ts'

/** Araç ikonu rozeti (ikon seçimi ve araç listeleri); haritadaki işaretle aynı çizim. */
export default function AracRozeti({ no, renk = 'var(--vurgu)', boyut = 30 }: { no: number; renk?: string; boyut?: number }) {
  return (
    <span className="arac-rozet" style={{ width: boyut, height: boyut, background: rozetArkaPlani(renk), color: renk }}
      dangerouslySetInnerHTML={{ __html: aracSimgesiSvg(no, Math.round(boyut * 0.8)) }} />
  )
}
