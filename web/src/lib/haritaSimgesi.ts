import { useSyncExternalStore } from 'react'

// Haritadaki araç işaretinin biçimi (Görünüm menüsü). users tablosunda karşılığı olmadığı için tarayıcıda saklanır.
// durum: durum renginde daire (hareketlide yön oku); arac: Araç Yönetimi'nde seçilen ikon, çerçevesi durum renginde.
export type HaritaSimgesi = 'durum' | 'arac'

export const SIMGELER: { deger: HaritaSimgesi; ad: string }[] = [
  { deger: 'durum', ad: 'Durum işareti' },
  { deger: 'arac', ad: 'Araç ikonu' },
]

const ANAHTAR = 'km-harita-simgesi'
const dinleyiciler = new Set<() => void>()

function oku(): HaritaSimgesi {
  try { return localStorage.getItem(ANAHTAR) === 'arac' ? 'arac' : 'durum' } catch { return 'durum' }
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
