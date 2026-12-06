-- TCP cihazlarının 2026-11-25 geçişinden sonra 17 haneli kimlikle yazılan verisini cihaz numarasına (clients.CIHAZID,
-- kimliğin 6.-15. haneleri) taşır. Gateway düzeltmesi (CihazKimligi) yayınlandıktan SONRA bir kez çalıştırılır:
--   sudo -u postgres psql -d karmobil -v ON_ERROR_STOP=1 -f tcp_kimlik_duzelt.sql
-- Yeniden çalıştırılabilir (ikinci seferde taşınacak satır kalmaz).
\set gecis '\'2026-11-25 20:24:43+03\''
BEGIN;

-- 1) Konumlar: her cihazın eski (Delphi) satırlarının son tarihinden sonraki uzun kimlikli satırlar.
--    Öncesi, geçişten önce pasif dinlemeyle yazılmış kopyalar: taşınmaz (geçmişte iki kez görünmesin).
WITH sinir AS (
    SELECT u.cihaz_id AS uzun, substr(u.cihaz_id, 6, 10) AS kisa,
           coalesce((SELECT max(s.tarih) FROM konum s
                     WHERE s.cihaz_id = substr(u.cihaz_id, 6, 10) AND s.alindi < :gecis), '-infinity') AS son
    FROM (SELECT DISTINCT cihaz_id FROM konum WHERE cihaz_id ~ '^[0-9]{17}$') u
)
UPDATE konum k SET cihaz_id = sinir.kisa
FROM sinir
WHERE k.cihaz_id = sinir.uzun AND k.tarih > sinir.son;

-- 2) Son durum: uzun kimlikli satır cihaz numarasına (daha yeniyse) aktarılır, sonra silinir.
INSERT INTO cihaz_durum (cihaz_id, son_sinyal, proto, ip, port, son_kod, konum_tarih, enlem, boylam, yon, hiz, kontak,
                         km, uydu, aku, guncellendi, adres)
SELECT substr(cihaz_id, 6, 10), son_sinyal, proto, ip, port, son_kod, konum_tarih, enlem, boylam, yon, hiz, kontak,
       km, uydu, aku, guncellendi, adres
FROM cihaz_durum WHERE cihaz_id ~ '^[0-9]{17}$'
ON CONFLICT (cihaz_id) DO UPDATE SET
    son_sinyal = excluded.son_sinyal, proto = excluded.proto, ip = excluded.ip, port = excluded.port,
    son_kod = excluded.son_kod, konum_tarih = excluded.konum_tarih, enlem = excluded.enlem, boylam = excluded.boylam,
    yon = excluded.yon, hiz = excluded.hiz, kontak = excluded.kontak, km = excluded.km, uydu = excluded.uydu,
    aku = excluded.aku, guncellendi = excluded.guncellendi, adres = excluded.adres
WHERE cihaz_durum.son_sinyal < excluded.son_sinyal;
DELETE FROM cihaz_durum WHERE cihaz_id ~ '^[0-9]{17}$';

-- 3) Alarmlar (geçişten sonra TCP için üretilmişse).
UPDATE alarm SET cihaz_id = substr(cihaz_id, 6, 10) WHERE cihaz_id ~ '^[0-9]{17}$';

COMMIT;

-- Kontrol: TCP araçlarının son konumu (clients 15 sn içinde ClientsEsitleyici ile güncellenir).
SELECT c.plaka, d.cihaz_id, d.konum_tarih
FROM cihaz_durum d JOIN eski.clients c ON c.cihazid = d.cihaz_id
WHERE d.proto = 'TCP' ORDER BY d.konum_tarih DESC;
