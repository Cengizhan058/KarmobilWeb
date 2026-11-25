#!/bin/bash
# Geçiş gecesi, Linux tarafı (Windows 10.58.27.158 KAPATILDIKTAN sonra). VM konsolundan çalıştırın (IP değişince SSH kopar):
#   sudo bash gecis.sh [e-posta]      (e-posta: Let's Encrypt süre uyarıları için, isteğe bağlı)
# Yaptıkları: IP .111 → .158, ARP duyurusu, PostgreSQL dinleme adresi, gateway'i başlatma, Let's Encrypt sertifikası.
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "sudo ile calistirin"; exit 1; }
ESKI=10.58.27.111; YENI=10.58.27.158; ARAYUZ=ens34; EPOSTA="${1:-}"

echo "== 0 On kontrol"
command -v arping >/dev/null || DEBIAN_FRONTEND=noninteractive apt-get install -y -q iputils-arping
if ping -c 2 -W 1 $YENI >/dev/null 2>&1 && ! ip -br a | grep -q "$YENI/"; then
    echo "HATA: $YENI hala yanit veriyor (Windows kapali degil). Durduruldu."; exit 1
fi

echo "== 1 IP: $ESKI -> $YENI"
f=$(grep -l "$ESKI" /etc/netplan/*.yaml | head -1)
if [ -n "$f" ]; then
    cp "$f" /root/$(basename "$f").gecis-oncesi
    sed -i "s#$ESKI/#$YENI/#" "$f"
    netplan apply
    sleep 3
fi
ip -br a show $ARAYUZ
arping -U -c 3 -I $ARAYUZ $YENI >/dev/null 2>&1 || true   # ağ geçidi/anahtar eski MAC'i unutsun
ping -c 2 -W 2 10.58.27.1 >/dev/null && echo "   ag gecidi erisilebilir" || echo "   UYARI: 10.58.27.1 yanit vermiyor"

echo "== 2 PostgreSQL dinleme adresi"
for c in /etc/postgresql/*/main/postgresql.conf /etc/postgresql/*/main/conf.d/*.conf; do
    [ -f "$c" ] && grep -q "$ESKI" "$c" && sed -i "s#$ESKI#$YENI#g" "$c" && echo "   $c"
done
grep -rl "$ESKI" /etc/postgresql/*/main/pg_hba.conf >/dev/null 2>&1 && echo "   NOT: pg_hba.conf icinde $ESKI geciyor, bakin"
systemctl restart postgresql
sleep 2

echo "== 3 Servisler"
systemctl restart karmobil-web
systemctl enable -q --now karmobil-gateway
sleep 5
systemctl is-active karmobil-web karmobil-gateway

echo "== 4 Sertifika (Let's Encrypt, takip + m.karmobil.com)"
if [ -n "$EPOSTA" ]; then e=(-m "$EPOSTA"); else e=(--register-unsafely-without-email); fi
certbot --nginx --non-interactive --agree-tos "${e[@]}" --no-redirect -d takip.karmobil.com -d m.karmobil.com \
    || echo "   UYARI: sertifika alinamadi (80 portu disaridan bu sunucuya gelmiyor olabilir). Sonra: certbot --nginx -d takip.karmobil.com -d m.karmobil.com --no-redirect"

echo "== Kontrol"
echo -n "https: "; curl -s --max-time 10 https://takip.karmobil.com/api/health || echo "ACILMADI"
echo; echo "gateway: curl -s http://127.0.0.1:8090/api/durum"
curl -s --max-time 5 http://127.0.0.1:8090/api/durum | head -c 600; echo
echo BITTI
