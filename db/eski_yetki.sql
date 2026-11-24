-- API kullanıcısının (web) eski şemaya erişimi: okuma/yazma, kimlik sayaçları ve fonksiyonlar.
-- eski_fonksiyonlar.sql ve eski_kimlik.sql'den sonra çalıştırılır. Yeniden çalıştırılabilir.

GRANT USAGE ON SCHEMA eski TO web;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA eski TO web;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA eski TO web;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA eski TO web;
-- Bildirim ayarı, cihaz programlama ve motor blokajı kaydı seçilen araçları işlem boyunca geçici tabloda tutar.
GRANT TEMPORARY ON DATABASE karmobil TO web;
