import { useSyncExternalStore } from 'react'

// Haritadaki araç işaretinin biçimi (Görünüm menüsü). users tablosunda karşılığı olmadığı için tarayıcıda saklanır.
// durum: durum renginde daire (hareketlide yön oku); arac: Araç Yönetimi'nde seçilen ikon, çerçevesi durum renginde.
export type HaritaSimgesi = 'durum' | 'arac'

export const SIMGELER: { deger: HaritaSimgesi; ad: string }[] = [
  { deger: 'arac', ad: 'Araç ikonu' },
  { deger: 'durum', ad: 'Durum işareti' },
]

const ANAHTAR = 'km-harita-simgesi'
const dinleyiciler = new Set<() => void>()

function oku(): HaritaSimgesi {
  // Varsayılan araç ikonu: Araç Yönetimi'nde seçilen ikon doğrudan haritada görünsün.
  try { return localStorage.getItem(ANAHTAR) === 'durum' ? 'durum' : 'arac' } catch { return 'arac' }
}

let deger = oku()

export function haritaSimgesiAyarla(d: HaritaSimgesi) {
  deger = d
  try { localStorage.setItem(ANAHTAR, d) } catch { /* yalnız bu oturumda geçerli olur */ }
  dinleyiciler.forEach(f => f())
}

export function useHaritaSimgesi(): HaritaSimgesi {
  return useSyncExternalStore(f => { dinleyiciler.add(f); return () => { dinleyiciler.delete(f) } }, () => deger)
}
