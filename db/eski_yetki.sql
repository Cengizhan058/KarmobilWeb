-- API kullanıcısının (web) eski şemaya erişimi: okuma/yazma, kimlik sayaçları ve fonksiyonlar.
-- eski_fonksiyonlar.sql ve eski_kimlik.sql'den sonra çalıştırılır. Yeniden çalıştırılabilir.

GRANT USAGE ON SCHEMA eski TO web;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA eski TO web;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA eski TO web;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA eski TO web;
-- Bildirim ayarı, cihaz programlama ve motor blokajı kaydı seçilen araçları işlem boyunca geçici tabloda tutar.
GRANT TEMPORARY ON DATABASE karmobil TO web;

-- Gateway kullanıcısı (geçişten sonra Gateway:EskiVeri = Postgres): komut kuyruğu, alarm ayarları ve alıcıları okur;
-- gönderilen komutu işaretler (tetikleyici cihazkomutlog'a yazar), alarm e-posta günlüğü, SMS kuyruğu ve SMS kredisi.
-- clients son durum alanlarını cihaz_durum'dan günceller (ClientsEsitleyici).
GRANT USAGE ON SCHEMA eski TO gateway;
GRANT SELECT ON ALL TABLES IN SCHEMA eski TO gateway;
GRANT UPDATE ON eski.cihazkomut, eski.users, eski.clients TO gateway;
GRANT INSERT ON eski.cihazkomutlog, eski.mailalarmlogs, eski.messageout TO gateway;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA eski TO gateway;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA eski TO gateway;
