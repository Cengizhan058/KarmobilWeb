-- Karmobil gateway şeması (PostgreSQL 18). Tekrar çalıştırılabilir; sunucuda karmobil_sahip üyesi kullanıcıyla:
--   psql -d karmobil -f sema.sql
-- Sahibi karmobil_sahip; gateway rolü yalnız yazar/okur, aylık bölümleri bolum_hazirla() ile açtırır.
SET ROLE karmobil_sahip;

-- Her paket ham haliyle (yeniden işleme ve inceleme için).
CREATE TABLE IF NOT EXISTS ham_paket (
    id          bigint GENERATED ALWAYS AS IDENTITY,
    alindi      timestamptz NOT NULL,
    proto       char(3)     NOT NULL,           -- UDP / TCP
    kaynak_ip   inet,
    kaynak_port integer,
    kod         text,
    sira        integer,
    cihaz_id    text,
    veri        text        NOT NULL,
    PRIMARY KEY (alindi, id)
) PARTITION BY RANGE (alindi);
CREATE INDEX IF NOT EXISTS ham_paket_cihaz ON ham_paket (cihaz_id, alindi DESC);

-- Konum paketleri (eski konumlar tablosunun karşılığı). Tarih cihazın gönderdiği an (UTC saklanır).
CREATE TABLE IF NOT EXISTS konum (
    id          bigint GENERATED ALWAYS AS IDENTITY,
    cihaz_id    text        NOT NULL,
    tarih       timestamptz NOT NULL,
    alindi      timestamptz NOT NULL,
    rapor_kodu  text        NOT NULL,
    sira        integer,
    enlem       double precision NOT NULL,
    boylam      double precision NOT NULL,
    hiz         smallint    NOT NULL,           -- km/s
    hiz_knot    real        NOT NULL,           -- cihazın gönderdiği ham değer
    yon         smallint    NOT NULL,
    uydu        smallint,
    km          double precision,               -- cihazın km sayacı
    yukseklik   real,
    kontak      boolean     NOT NULL,
    ip          inet,
    durum       text,                           -- eski SITUATIONS (AT türetmelerinde ör. AT0A1)
    alarm       text,                           -- eski ALARM (ör. AKU ENERJISI KESILDI)
    PRIMARY KEY (tarih, id)
) PARTITION BY RANGE (tarih);
ALTER TABLE konum ADD COLUMN IF NOT EXISTS durum text, ADD COLUMN IF NOT EXISTS alarm text;
-- Adres (eski konumlar.KONUM; gateway eski haritadan bulur). Kolon yokken gateway adressiz yazar.
ALTER TABLE konum ADD COLUMN IF NOT EXISTS adres text;
CREATE INDEX IF NOT EXISTS konum_cihaz_tarih ON konum (cihaz_id, tarih DESC);

-- Cihazın son durumu (eski clients.SK* / KONTROLTARIH / IPNO / CONNTYPE alanlarının karşılığı).
CREATE TABLE IF NOT EXISTS cihaz_durum (
    cihaz_id        text PRIMARY KEY,
    son_sinyal      timestamptz NOT NULL,
    proto           char(3),
    ip              inet,
    port            integer,
    son_kod         text,
    konum_tarih     timestamptz,
    enlem           double precision,
    boylam          double precision,
    hiz             smallint,
    yon             smallint,
    kontak          boolean,
    km              double precision,
    uydu            smallint,
    gsm             text,                       -- VN
    imsi            text,                       -- VA
    model           text,                       -- VV 1. alan
    surum           text,                       -- VV 2. alan
    aku             text,                       -- GB alanları (ham)
    guncellendi     timestamptz NOT NULL DEFAULT now()
);

ALTER TABLE cihaz_durum ADD COLUMN IF NOT EXISTS adres text;  -- son konumun adresi (eski clients.SKKONUM)

-- Aylık bölüm açar (yoksa). Gateway her açılışta ve günde bir bu ay + sonraki ay için çağırır.
CREATE OR REPLACE FUNCTION bolum_hazirla(ay date) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
DECLARE
    bas date := date_trunc('month', ay)::date;
    son date := (date_trunc('month', ay) + interval '1 month')::date;
    ek  text := to_char(bas, 'YYYY_MM');
BEGIN
    EXECUTE format('CREATE TABLE IF NOT EXISTS %I PARTITION OF konum FOR VALUES FROM (%L) TO (%L)', 'konum_' || ek, bas, son);
    EXECUTE format('CREATE TABLE IF NOT EXISTS %I PARTITION OF ham_paket FOR VALUES FROM (%L) TO (%L)', 'ham_paket_' || ek, bas, son);
END $$;
REVOKE ALL ON FUNCTION bolum_hazirla(date) FROM PUBLIC;

-- Cihaz saati bozuk gelirse (çok eski / ileri tarih) satır kaybolmasın.
CREATE TABLE IF NOT EXISTS konum_varsayilan PARTITION OF konum DEFAULT;
CREATE TABLE IF NOT EXISTS ham_paket_varsayilan PARTITION OF ham_paket DEFAULT;

-- Alarm servisinin ürettiği alarmlar (eski checkAlarms'ın konumlar'a yazdığı AH/XH/XD/XR/XE/BA satırlarının karşılığı).
-- Tarih alarmı doğuran konumun GPS anı (UTC); gonderildi e-posta/SMS gönderilince dolar.
CREATE TABLE IF NOT EXISTS alarm (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    cihaz_id    text        NOT NULL,
    plaka       text        NOT NULL,
    tarih       timestamptz NOT NULL,
    kod         text        NOT NULL,           -- AH, XH, XD, XR, XE, BA
    baslik      text        NOT NULL,           -- ör. HIZ ALARMI, BÖLGE GİRİŞ ALARMI (marmara)
    konum_id    bigint,
    enlem       double precision,
    boylam      double precision,
    hiz         smallint,
    kontak      boolean,
    km          double precision,
    olusturuldu timestamptz NOT NULL DEFAULT now(),
    gonderildi  timestamptz
);
CREATE INDEX IF NOT EXISTS alarm_cihaz_tarih ON alarm (cihaz_id, tarih DESC);

GRANT USAGE ON SCHEMA public TO gateway;
GRANT SELECT, INSERT ON ham_paket, konum TO gateway;
GRANT SELECT, INSERT, UPDATE ON cihaz_durum TO gateway;
GRANT EXECUTE ON FUNCTION bolum_hazirla(date) TO gateway;
GRANT SELECT, INSERT, UPDATE ON alarm TO gateway;
GRANT SELECT ON alarm TO web;

RESET ROLE;
