import { aracSimgesiSvg } from '../lib/aracSimgeleri.ts'

/** Araç ikonu (ikon seçimi ve araç listeleri); haritadaki işaretle aynı kuşbakışı çizim. */
export default function AracRozeti({ no, renk = 'var(--vurgu)', boyut = 30 }: { no: number; renk?: string; boyut?: number }) {
  return <span className="arac-rozet" style={{ width: boyut, height: boyut, color: renk }} dangerouslySetInnerHTML={{ __html: aracSimgesiSvg(no, boyut) }} />
}
