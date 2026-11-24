-- Eski MSSQL (requests) fonksiyonlarının PostgreSQL karşılıkları, eski şemada.
-- API'nin kullandığı skaler fonksiyonlar aynı adla (küçük harf) ve aynı sonuçla; T-SQL'deki tamsayı bölme ve
-- float → bigint kesme davranışı korunur. Rapor yordamlarının gövdeleri API'de sorgu olarak durur (bkz. api/Data).
-- Yeniden çalıştırılabilir (CREATE OR REPLACE).

SET search_path = eski, public;

-- ---------------------------------------------------------------------------
-- T-SQL yardımcıları
-- ---------------------------------------------------------------------------

-- GETDATE(): sunucunun yerel saati (eski veriler Europe/Istanbul yerel saatle, saat dilimsiz).
CREATE OR REPLACE FUNCTION eski.getdate() RETURNS timestamp
LANGUAGE sql STABLE AS $$ SELECT (now() AT TIME ZONE 'Europe/Istanbul')::timestamp(3) $$;

-- DATEDIFF(birim, a, b): T-SQL gibi aradaki birim SINIRI sayısı (ör. 10:59:59 → 11:00:00 = 1 saat).
CREATE OR REPLACE FUNCTION eski.datediff(birim text, a timestamp, b timestamp) RETURNS bigint
LANGUAGE sql IMMUTABLE AS $$
  SELECT CASE lower(birim)
    WHEN 'second' THEN (extract(epoch FROM date_trunc('second', b)) - extract(epoch FROM date_trunc('second', a)))::bigint
    WHEN 'minute' THEN ((extract(epoch FROM date_trunc('minute', b)) - extract(epoch FROM date_trunc('minute', a))) / 60)::bigint
    WHEN 'hour'   THEN ((extract(epoch FROM date_trunc('hour', b)) - extract(epoch FROM date_trunc('hour', a))) / 3600)::bigint
    WHEN 'day'    THEN (b::date - a::date)::bigint
    WHEN 'month'  THEN ((extract(year FROM b) - extract(year FROM a)) * 12 + extract(month FROM b) - extract(month FROM a))::bigint
    WHEN 'year'   THEN (extract(year FROM b) - extract(year FROM a))::bigint
  END $$;

-- İki nokta arası metre (küresel; SQL Server geography'nin elipsoid hesabından en çok %0,5 farklı).
CREATE OR REPLACE FUNCTION eski.mesafe_m(boylam1 float8, enlem1 float8, boylam2 float8, enlem2 float8) RETURNS float8
LANGUAGE sql IMMUTABLE AS $$
  SELECT 2 * 6371008.8 * asin(sqrt(
    power(sin(radians(enlem2 - enlem1) / 2), 2) +
    cos(radians(enlem1)) * cos(radians(enlem2)) * power(sin(radians(boylam2 - boylam1) / 2), 2))) $$;

-- MSSQL ROUND(float, n): float'ın tam ikili değeri yuvarlanır (7.05 aslında 7.0499… → 7.0). PostgreSQL float → numeric
-- dönüşümü kısa gösterimi (7.05) kullandığı için önce tam değer çıkarılır: 2 ile çarpmak floatta kayıpsızdır.
CREATE OR REPLACE FUNCTION eski.mssql_round(x float8, basamak int) RETURNS float8
LANGUAGE plpgsql IMMUTABLE AS $$
DECLARE
  n float8 := abs(x); k int := 0;
BEGIN
  IF x IS NULL THEN RETURN NULL; END IF;
  WHILE n <> trunc(n) AND k < 1100 LOOP n := n * 2; k := k + 1; END LOOP;
  RETURN (sign(x) * round(n::bigint::numeric / power(2::numeric, k), basamak))::float8;
END $$;

-- ---------------------------------------------------------------------------
-- Eski skaler fonksiyonlar
-- ---------------------------------------------------------------------------

-- dbo.aktifMi: son 7 gün içinde sinyal verdiyse 1.
CREATE OR REPLACE FUNCTION eski.aktifmi(tarih timestamp) RETURNS bigint
LANGUAGE sql STABLE AS $$ SELECT CASE WHEN eski.datediff('day', tarih, eski.getdate()) <= 7 THEN 1 ELSE 0 END $$;

-- dbo.mesafeHesapla: aralıktaki ilk ve son konumun sayaç farkı, km'ye yuvarlanmış metre.
CREATE OR REPLACE FUNCTION eski.mesafehesapla(cihaz text, t1 timestamp, t2 timestamp) RETURNS bigint
LANGUAGE sql STABLE AS $$
  SELECT coalesce(round(((
           trunc((SELECT mesafe FROM eski.konumlar WHERE cihazid = cihaz AND tarih BETWEEN t1 AND t2 ORDER BY tarih DESC LIMIT 1))::bigint -
           trunc((SELECT mesafe FROM eski.konumlar WHERE cihazid = cihaz AND tarih BETWEEN t1 AND t2 ORDER BY tarih ASC LIMIT 1))::bigint
         ) / 1000)::numeric, 0)::bigint * 1000, 0) $$;

-- dbo.filoBul: aracın kullanıcıya ait gruplarının adları (virgülle), yoksa '-'.
CREATE OR REPLACE FUNCTION eski.filobul(kullanici bigint, arac bigint) RETURNS text
LANGUAGE sql STABLE AS $$
  SELECT coalesce((SELECT string_agg(groupname, ',') FROM eski.groups
                   WHERE id IN (SELECT groupid FROM eski.groupmembers WHERE clientid = arac) AND userid = kullanici), '-') $$;

-- dbo.gp_filoIds: aracın grup kimlikleri (virgülle), yoksa '0'.
CREATE OR REPLACE FUNCTION eski.gp_filoids(arac bigint) RETURNS text
LANGUAGE sql STABLE AS $$
  SELECT coalesce((SELECT string_agg(groupid::text, ',') FROM eski.groupmembers WHERE clientid = arac), '0') $$;

-- dbo.surucuBul: kart kimliğine göre sürücü adı (kullanıcının ya da üst kullanıcısının kartları), yoksa kimliğin kendisi.
CREATE OR REPLACE FUNCTION eski.surucubul(kullanici bigint, kimlik text) RETURNS text
LANGUAGE sql STABLE AS $$
  SELECT coalesce((SELECT adsoyad FROM eski.surucukimlik WHERE kimlikid = kimlik
                     AND (userid = kullanici OR userid IN (SELECT groupid FROM eski.users WHERE groupid <> 0 AND id = kullanici))
                   LIMIT 1), kimlik) $$;

-- dbo.surucuAdi: kart kimliğine göre sürücü adı (kullanıcıdan bağımsız).
CREATE OR REPLACE FUNCTION eski.surucuadi(kimlik text) RETURNS text
LANGUAGE sql STABLE AS $$ SELECT coalesce((SELECT adsoyad FROM eski.surucukimlik WHERE kimlikid = kimlik LIMIT 1), kimlik) $$;

-- dbo.kadranKm: kadran (gösterge) km = (cihaz sayacı - kadran girildiğindeki sayaç) / 1000 + girilen kadran km.
CREATE OR REPLACE FUNCTION eski.kadrankm(cihaz text) RETURNS bigint
LANGUAGE sql STABLE AS $$
  SELECT coalesce(greatest(
           (trunc(c.skmesafe)::bigint - trunc((SELECT mesafe FROM eski.kadran WHERE cihazid = cihaz LIMIT 1))::bigint) / 1000
           + trunc(c.kadran_km)::bigint, 0), 0)
  FROM (SELECT 1) x LEFT JOIN LATERAL (SELECT skmesafe, kadran_km FROM eski.clients WHERE cihazid = cihaz LIMIT 1) c ON true $$;

-- dbo.gunlukMesafe: bugünkü mesafe (mesafe tablosu, km).
CREATE OR REPLACE FUNCTION eski.gunlukmesafe(cihaz text) RETURNS bigint
LANGUAGE sql STABLE AS $$
  SELECT coalesce((SELECT trunc(coalesce((maxm - minm) / 1000, 0))::bigint FROM eski.mesafe
                   WHERE tarih = eski.getdate()::date AND cihazid = cihaz LIMIT 1), 0) $$;

-- dbo.checkPOI: kullanıcının noktalarından yarıçapı içinde olanın adı "(AD)", yoksa ''.
-- Eski fonksiyon noktayı geography POINT(Y X) olarak kuruyordu (geography sırası boylam enlem; Y = enlem ilk sırada),
-- userpoints.POINT da aynı sırayla (Y X). Aynı (ters) yorum korunur ki mesafe ve sonuç eskisiyle aynı olsun.
-- POINT yerine X/Y kolonları kullanılır: yeni eklenen noktaların POINT'i yok (eskide hesaplanan kolondu).
CREATE OR REPLACE FUNCTION eski.checkpoi(kullanici bigint, kx float8, ky float8) RETURNS text
LANGUAGE sql STABLE AS $$
  SELECT coalesce(upper('(' || (
    SELECT up.title FROM eski.userpoints up
    WHERE up.layerid IN (SELECT id FROM eski.layers WHERE userid = kullanici)
      AND eski.mesafe_m(up.y, up.x, ky, kx) < up.diameter
    LIMIT 1) || ')'), '') $$;

-- dbo.gp_getUserClients: kullanıcının (ya da grubun) alt gruplarıyla birlikte araçları.
CREATE OR REPLACE FUNCTION eski.gp_getuserclients(kullanici bigint, grup bigint) RETURNS TABLE (clientid bigint)
LANGUAGE sql STABLE AS $$
  WITH RECURSIVE cte(id) AS (
    SELECT g.id FROM eski.groups g, eski.usergroups ug
    WHERE (ug.userid = kullanici AND ug.groupid = g.id AND grup = 0) OR (g.id = grup AND grup <> 0)
    UNION ALL
    SELECT p.id FROM eski.groups p JOIN cte c ON c.id = p.parentid)
  SELECT c.id::bigint FROM eski.groupmembers gm, eski.groups g, eski.clients c
  WHERE gm.groupid = g.id AND c.status = 1 AND c.id = gm.clientid AND g.id IN (SELECT id FROM cte) $$;

-- Süreler eskisi gibi toplanır: saniye / 60.0 MSSQL'de 6 ondalıkta kesilen decimal, toplam float, sonunda MSSQL ROUND.
-- dbo.rolantiSuresi: kontak açık ve hız < 5 olan, en az 5 dakikalık dönemlerin toplamı (dk, 1 ondalık).
CREATE OR REPLACE FUNCTION eski.rolantisuresi(cihaz text, t1 timestamp, t2 timestamp) RETURNS float8
LANGUAGE plpgsql STABLE AS $$
DECLARE
  r record; hiz int; rs boolean := false; rh1 timestamp; sure float8 := 0;
  eski_hiz int; eski_kontak int; dk float8;
BEGIN
  FOR r IN SELECT tarih, konumlar.hiz AS h, kontak FROM eski.konumlar
           WHERE tarih BETWEEN t1 AND t2 AND cihazid = cihaz ORDER BY tarih LOOP
    hiz := CASE WHEN r.h < 5 THEN 0 ELSE r.h END;
    IF r.kontak = 1 AND hiz = 0 AND (eski_hiz > 0 OR eski_hiz IS NULL OR eski_kontak = 0 OR eski_kontak IS NULL) AND NOT rs THEN
      rs := true; rh1 := r.tarih;
    END IF;
    IF ((r.kontak = 1 AND hiz > 0 AND eski_hiz = 0) OR r.kontak = 0) AND rs THEN
      rs := false;
      dk := trunc(eski.datediff('second', rh1, r.tarih) / 60.0, 6);
      IF dk >= 5 THEN sure := sure + dk; END IF;
    END IF;
    eski_hiz := hiz; eski_kontak := r.kontak;
  END LOOP;
  RETURN eski.mssql_round(sure, 1);
END $$;

-- dbo.hareketSuresi: kontak açıkken hızın 5 ve üstünde olduğu dönemlerin toplamı (dk, 1 ondalık).
CREATE OR REPLACE FUNCTION eski.hareketsuresi(cihaz text, t1 timestamp, t2 timestamp) RETURNS float8
LANGUAGE plpgsql STABLE AS $$
DECLARE
  r record; hiz int; rs boolean := false; rh1 timestamp; sure float8 := 0; eski_hiz int;
BEGIN
  FOR r IN SELECT tarih, konumlar.hiz AS h, kontak FROM eski.konumlar
           WHERE tarih BETWEEN t1 AND t2 AND cihazid = cihaz ORDER BY tarih LOOP
    hiz := CASE WHEN r.h < 5 THEN 0 ELSE r.h END;
    IF r.kontak = 1 AND hiz > 0 AND (eski_hiz = 0 OR eski_hiz IS NULL) AND NOT rs THEN
      rs := true; rh1 := r.tarih;
    END IF;
    IF hiz = 0 AND eski_hiz > 0 AND rs THEN
      rs := false;
      sure := sure + trunc(eski.datediff('second', rh1, r.tarih) / 60.0, 6);
    END IF;
    eski_hiz := hiz;
  END LOOP;
  RETURN eski.mssql_round(sure, 1);
END $$;
