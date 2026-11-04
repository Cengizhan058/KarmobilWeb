import { Navigate, Route, Routes } from 'react-router-dom'
import KorumaliRota from './components/KorumaliRota.tsx'
import Duzen from './components/Duzen.tsx'
import Giris from './pages/Giris.tsx'
import Harita from './pages/Harita.tsx'
import YapimAsamasinda from './pages/YapimAsamasinda.tsx'
import Gecmis from './pages/Gecmis.tsx'
import Rapor from './pages/Rapor.tsx'
import Islemler from './pages/Islemler.tsx'
import AracYonetimi from './pages/AracYonetimi.tsx'
import GrupYonetimi from './pages/GrupYonetimi.tsx'
import ArizaliAraclar from './pages/ArizaliAraclar.tsx'
import CihazSagligi from './pages/CihazSagligi.tsx'
import Giderler from './pages/Giderler.tsx'
import Ruhsat from './pages/Ruhsat.tsx'
import MesaiSaatleri from './pages/MesaiSaatleri.tsx'
import RfidKartlari from './pages/RfidKartlari.tsx'
import Liste from './pages/Liste.tsx'
import Gostergeler from './pages/Gostergeler.tsx'
import Mesajlar from './pages/Mesajlar.tsx'
import Dvr from './pages/Dvr.tsx'
import Destek from './pages/Destek.tsx'
import BildirimAyarlari from './pages/BildirimAyarlari.tsx'
import AltKullanicilar from './pages/AltKullanicilar.tsx'
import SifreDegistir from './pages/SifreDegistir.tsx'
import CihazProgramlama from './pages/CihazProgramlama.tsx'
import AkilliBlokaj from './pages/AkilliBlokaj.tsx'
import YoneticiAraclar from './pages/YoneticiAraclar.tsx'
import YoneticiKullanicilar from './pages/YoneticiKullanicilar.tsx'
import YoneticiFirmalar from './pages/YoneticiFirmalar.tsx'
import YoneticiRapor from './pages/YoneticiRapor.tsx'
import YoneticiAbonelik from './pages/YoneticiAbonelik.tsx'
import YoneticiKartlar from './pages/YoneticiKartlar.tsx'
import YoneticiMesaj from './pages/YoneticiMesaj.tsx'
import YoneticiYetkiler from './pages/YoneticiYetkiler.tsx'

export default function App() {
  return (
    <Routes>
      <Route path="/giris" element={<Giris />} />
      <Route element={<KorumaliRota><Duzen /></KorumaliRota>}>
        <Route index element={<Harita />} />
        <Route path="gecmis" element={<Gecmis />} />
        <Route path="rapor/:kod" element={<Rapor />} />
        <Route path="islemler" element={<Islemler />} />
        <Route path="arac-yonetimi" element={<AracYonetimi />} />
        <Route path="grup-yonetimi" element={<GrupYonetimi />} />
        <Route path="arizali-araclar" element={<ArizaliAraclar />} />
        <Route path="cihaz-sagligi" element={<CihazSagligi />} />
        <Route path="gider/:tur" element={<Giderler />} />
        <Route path="ruhsat" element={<Ruhsat />} />
        <Route path="mesai-saatleri" element={<MesaiSaatleri />} />
        <Route path="rfid" element={<RfidKartlari />} />
        <Route path="liste/:anahtar" element={<Liste />} />
        <Route path="gostergeler" element={<Gostergeler />} />
        <Route path="mesajlar" element={<Mesajlar />} />
        <Route path="dvr" element={<Dvr />} />
        <Route path="bildirim-ayarlari" element={<BildirimAyarlari />} />
        <Route path="alt-kullanicilar" element={<AltKullanicilar />} />
        <Route path="sifre" element={<SifreDegistir />} />
        <Route path="cihaz-programlama" element={<CihazProgramlama />} />
        <Route path="akilli-blokaj" element={<AkilliBlokaj />} />
        <Route path="destek" element={<Destek />} />
        <Route path="yonetici/araclar" element={<YoneticiAraclar />} />
        <Route path="yonetici/kullanicilar" element={<YoneticiKullanicilar />} />
        <Route path="yonetici/firmalar" element={<YoneticiFirmalar />} />
        <Route path="yonetici/rapor/:kod" element={<YoneticiRapor />} />
        <Route path="yonetici/abonelik" element={<YoneticiAbonelik />} />
        <Route path="yonetici/kartlar" element={<YoneticiKartlar />} />
        <Route path="yonetici/mesaj" element={<YoneticiMesaj />} />
        <Route path="yonetici/yetkiler" element={<YoneticiYetkiler />} />
        <Route path="yapim/:id" element={<YapimAsamasinda />} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
