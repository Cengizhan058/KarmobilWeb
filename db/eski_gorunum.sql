-- Eski MSSQL görünümlerinden API'nin kullandığı: fms_toplammasraflar (gider esnek raporu). Yeniden çalıştırılabilir.
-- T-SQL'deki '+' birleştirme '||' oldu (ikisinde de NULL içeren birleştirme NULL döner); concat aynı.

CREATE OR REPLACE VIEW eski.fms_toplammasraflar AS
SELECT 'Ceza' AS rpturu, r.cihazid, r.tarih, (r.cezamaddesi || ' ' || r.cezakonusu) AS urun, r.fiyat, r.aciklama, 'fms_ceza' AS rptable
FROM eski.fms_ceza r
UNION
SELECT 'Diğer', r.cihazid, r.tarih, (r.turu || '/' || r.masrafnedeni), r.fiyat, r.aciklama, 'fms_digermasraf'
FROM eski.fms_digermasraf r
UNION
SELECT 'Kaza', r.cihazid, r.tarih, r.kazanedeni, r.fiyat, ('Şoför:' || r.sofor || ', ' || r.hasar || '.' || r.aciklama), 'fms_kaza'
FROM eski.fms_kaza r
UNION
SELECT 'Lastik', r.cihazid, r.tarih, concat(r.adet, ' adet ', r.hangilastik, ' lastik'), r.fiyat, concat(r.degisimnedeni, '. ', r.aciklama), 'fms_lastik'
FROM eski.fms_lastik r
UNION
SELECT 'MTV', r.cihazid, r.tarih, concat(r.yil, ' ', r.taksit), r.fiyat, r.aciklama, 'fms_mtv'
FROM eski.fms_mtv r
UNION
SELECT 'Muayene', r.cihazid, r.tarih, r.islem, r.fiyat, concat('Yaptıran:', r.yaptiran, '. ', r.aciklama), 'fms_muayene'
FROM eski.fms_muayene r
UNION
SELECT 'OGS-HGS', r.cihazid, r.tarih, r.turu, r.fiyat, concat(r.odemekanali, '. ', r.aciklama), 'fms_ogs'
FROM eski.fms_ogs r
UNION
SELECT 'Periyodik', r.cihazid, r.tarih, r.islem, r.fiyat, concat(r.yapildigiyer, ' / ', r.aciklama), 'fms_periyodik'
FROM eski.fms_periyodik r
UNION
SELECT 'Sigorta', r.cihazid, r.tarih, concat(r.tipi, ' ', r.sigortafirmasi), r.fiyat, concat('Tramer:', r.tramerno, ' ', r.aciklama), 'fms_sigorta'
FROM eski.fms_sigorta r
UNION
SELECT 'Yakıt', r.cihazid, r.tarih, concat(r.litre, ' Litre, ', r.turu), r.fiyat, concat(r.odemesekli, ' ile ödendi. ', r.aciklama), 'fms_yakit'
FROM eski.fms_yakit r;

GRANT SELECT ON eski.fms_toplammasraflar TO web;
