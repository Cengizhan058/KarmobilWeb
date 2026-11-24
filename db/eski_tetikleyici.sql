-- Eski MSSQL tetikleyicilerinden gerekenlerin PostgreSQL karşılıkları (eski şema). Yeniden çalıştırılabilir.
-- Alınmayanlar: clients_update (eski gateway'in clients'a yazdığı anlarda ısı/yakıt alarmı; yeni gateway clients'a yazmaz,
-- ısı alarmı kullanılmıyor), firmalar_update (müşteri temsilcisi değişince e-posta; yeni panel bu alanı değiştirmez).

SET search_path = eski, public;

-- clients_del: araç silinince kullanıcı/grup bağları, e-posta/SMS alıcıları ve uyarı seçimleri silinir (konum geçmişi kalır).
CREATE OR REPLACE FUNCTION eski.clients_del() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  DELETE FROM eski.userclients WHERE clientid = OLD.id;
  DELETE FROM eski.groupmembers WHERE clientid = OLD.id;
  DELETE FROM eski.mailalarm WHERE cihazid = OLD.cihazid;
  DELETE FROM eski.smsalarm WHERE cihazid = OLD.cihazid;
  DELETE FROM eski.uyarilar WHERE cihazid = OLD.cihazid;
  RETURN OLD;
END $$;

DROP TRIGGER IF EXISTS clients_del ON eski.clients;
CREATE TRIGGER clients_del AFTER DELETE ON eski.clients FOR EACH ROW EXECUTE FUNCTION eski.clients_del();

-- cihazkomut_loging: anlık konum (SK) dışındaki komut yazımları ve gönderilme (STATUS 0 → 1) cihazkomutlog'a işlenir
-- (cihaz programlama geçmişi raporu buradan okur).
CREATE OR REPLACE FUNCTION eski.cihazkomut_loging() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.komut <> 'SK' AND NEW.status < 2 THEN
    INSERT INTO eski.cihazkomutlog (cihazid, ipno, komut, str1, str2, str3, str4, num1, num2, num3, num4, status, tarih, uid)
    VALUES (NEW.cihazid, NEW.ipno, NEW.komut, NEW.str1, NEW.str2, NEW.str3, NEW.str4, NEW.num1, NEW.num2, NEW.num3, NEW.num4,
            NEW.status, NEW.tarih, NEW.uid);
  END IF;
  RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS cihazkomut_loging ON eski.cihazkomut;
CREATE TRIGGER cihazkomut_loging AFTER INSERT OR UPDATE ON eski.cihazkomut FOR EACH ROW EXECUTE FUNCTION eski.cihazkomut_loging();
