#!/bin/bash
# Karmobil Linux kurulumu / güncellemesi (10.58.27.111, sonra .158). Paket klasöründe: sudo bash kur.sh
# Yeniden çalıştırılabilir: yeni sürümü kopyalar, web servisini yeniden başlatır; gateway çalışıyorsa onu da.
# Gateway servisi ilk kurulumda BAŞLATILMAZ (Delphi kapanana kadar 6080 Windows'ta); geçiş günü: systemctl enable --now karmobil-gateway
set -euo pipefail
cd "$(dirname "$0")"
[ "$(id -u)" = 0 ] || { echo "sudo ile calistirin: sudo bash kur.sh"; exit 1; }

echo "== 1/6 Paketler (nginx, certbot)"
if ! command -v nginx >/dev/null || ! command -v certbot >/dev/null; then
    apt-get update -q
    DEBIAN_FRONTEND=noninteractive apt-get install -y -q nginx certbot python3-certbot-nginx
fi

echo "== 2/6 Kullanici ve klasorler"
id karmobil >/dev/null 2>&1 || useradd --system --home-dir /opt/karmobil --shell /usr/sbin/nologin karmobil
install -d -o root -g karmobil -m 755 /opt/karmobil /opt/karmobil/web /opt/karmobil/gateway
install -d -o root -g karmobil -m 750 /etc/karmobil
install -d -o karmobil -g karmobil -m 755 /var/log/karmobil

echo "== 3/6 Ayar dosyalari (/etc/karmobil)"
for f in web.env gateway.env; do
    if [ -f "$f" ]; then install -o root -g karmobil -m 640 "$f" /etc/karmobil/$f; shred -u "$f" 2>/dev/null || rm -f "$f"; fi
    [ -f /etc/karmobil/$f ] || { echo "HATA: /etc/karmobil/$f yok (baglanti bilgisi)"; exit 1; }
done
if ! grep -q '^Auth__SecretKey=' /etc/karmobil/web.env; then
    echo "Auth__SecretKey=$(openssl rand -base64 48 | tr -d '\n')" >> /etc/karmobil/web.env
    echo "   yeni oturum anahtari uretildi (kullanicilar bir kez yeniden giris yapar)"
fi

echo "== 4/6 Uygulama dosyalari"
gw_calisiyor=0; systemctl is-active -q karmobil-gateway 2>/dev/null && gw_calisiyor=1
systemctl stop karmobil-web 2>/dev/null || true
[ $gw_calisiyor = 1 ] && systemctl stop karmobil-gateway
# Map (adres haritası, ~900 MB) pakette değil; ayrıca kopyalanır ve silinmez.
rsync -a --delete --exclude 'logs/' web/ /opt/karmobil/web/
rsync -a --delete --exclude 'Map/' gateway/ /opt/karmobil/gateway/
if [ -f Map/default.map ]; then install -d -o root -g karmobil -m 755 /opt/karmobil/gateway/Map; mv -f Map/default.map /opt/karmobil/gateway/Map/default.map; fi
[ -f /opt/karmobil/gateway/Map/default.map ] || echo "   UYARI: adres haritasi yok (/opt/karmobil/gateway/Map/default.map); konumlar adressiz yazilir"
chown -R root:karmobil /opt/karmobil/web /opt/karmobil/gateway
chmod -R u=rwX,g=rX,o=rX /opt/karmobil/web /opt/karmobil/gateway
chmod 755 /opt/karmobil/web/Karmobil.Api /opt/karmobil/gateway/Karmobil.Gateway

echo "== 5/6 Servisler"
install -m 644 karmobil-web.service karmobil-gateway.service /etc/systemd/system/
systemctl daemon-reload
systemctl enable -q karmobil-web
systemctl restart karmobil-web
[ $gw_calisiyor = 1 ] && systemctl start karmobil-gateway

echo "== 6/6 Nginx"
install -m 644 karmobil.nginx /etc/nginx/sites-available/karmobil
# certbot'un eklediği HTTPS bloğu varsa üzerine yazma
if [ -f /etc/nginx/sites-enabled/karmobil ] && grep -q 'managed by Certbot' /etc/nginx/sites-enabled/karmobil 2>/dev/null; then
    echo "   mevcut (sertifikali) nginx ayari korundu"
else
    ln -sf /etc/nginx/sites-available/karmobil /etc/nginx/sites-enabled/karmobil
fi
rm -f /etc/nginx/sites-enabled/default
nginx -t -q && systemctl reload nginx

echo "== Kontrol"
for i in $(seq 1 20); do curl -sf http://127.0.0.1:5280/api/health >/dev/null && break; sleep 1; done
echo -n "web: "; curl -s http://127.0.0.1:5280/api/health || echo "ACILMADI: journalctl -u karmobil-web -n 50"
echo; echo -n "nginx: "; curl -s -H 'Host: takip.karmobil.com' http://127.0.0.1/api/health || echo "HATA"
echo; echo -n "gateway: "; systemctl is-active karmobil-gateway || true
echo "BITTI"
