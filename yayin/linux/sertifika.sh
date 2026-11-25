#!/bin/bash
# IIS'teki *.karmobil.com sertifikasını (PFX) Nginx'e kurar: sudo bash sertifika.sh karmobil.pfx
# PFX parolası sorulur. PFX dosyası kurulumdan sonra silinir. Ayrıca güvenlik duvarı (ufw) açıksa gerekli portları açar.
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "sudo ile calistirin"; exit 1; }
pfx="${1:-karmobil.pfx}"; [ -f "$pfx" ] || { echo "PFX yok: $pfx"; exit 1; }
read -r -s -p "PFX parolasi: " PFXPASS; echo; export PFXPASS

d=/etc/karmobil/ssl; install -d -o root -g root -m 700 $d
p12() { openssl pkcs12 -in "$pfx" -passin env:PFXPASS "$@" 2>/dev/null || openssl pkcs12 -legacy -in "$pfx" -passin env:PFXPASS "$@"; }
p12 -clcerts -nokeys -out $d/sunucu.pem
p12 -cacerts -nokeys -chain -out $d/zincir.pem || : > $d/zincir.pem
p12 -nocerts -nodes -out $d/karmobil.key
# Nginx: önce sunucu sertifikası, sonra ara sertifikalar (sadece BEGIN/END blokları)
cat $d/sunucu.pem $d/zincir.pem | sed -n '/-----BEGIN/,/-----END/p' > $d/karmobil.crt
sed -n '/-----BEGIN/,/-----END/p' -i $d/karmobil.key
chmod 600 $d/*; rm -f $d/sunucu.pem $d/zincir.pem
unset PFXPASS

# Anahtar ile sertifika eşleşiyor mu
[ "$(openssl x509 -noout -pubkey -in $d/karmobil.crt | sha256sum)" = "$(openssl pkey -pubout -in $d/karmobil.key | sha256sum)" ] \
    || { echo "HATA: anahtar sertifikayla eslesmiyor"; exit 1; }
openssl x509 -noout -subject -enddate -in $d/karmobil.crt

cat > /etc/nginx/sites-available/karmobil-ssl <<'EOF'
# *.karmobil.com (IIS'ten aktarılan sertifika; sertifika.sh). http (80) bloğu karmobil dosyasında.
server {
    listen 443 ssl default_server;
    listen [::]:443 ssl default_server;
    http2 on;
    server_name takip.karmobil.com m.karmobil.com yeni.karmobil.com;

    ssl_certificate     /etc/karmobil/ssl/karmobil.crt;
    ssl_certificate_key /etc/karmobil/ssl/karmobil.key;
    ssl_protocols TLSv1.2 TLSv1.3;
    ssl_session_cache shared:SSL:10m;

    client_max_body_size 20m;

    location / {
        proxy_pass http://127.0.0.1:5280;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_read_timeout 300s;
        proxy_send_timeout 300s;
    }
}
EOF
ln -sf /etc/nginx/sites-available/karmobil-ssl /etc/nginx/sites-enabled/karmobil-ssl
nginx -t -q && systemctl reload nginx
shred -u "$pfx" 2>/dev/null || rm -f "$pfx"

if ufw status | grep -q 'Status: active'; then
    ufw allow 80/tcp; ufw allow 443/tcp; ufw allow 6080/tcp; ufw allow 6080/udp
    ufw allow from 10.0.0.0/8 to any port 8090 proto tcp
    echo "ufw kurallari eklendi"
else
    echo "ufw kapali (kural eklenmedi)"
fi
echo -n "https: "; curl -sk --resolve takip.karmobil.com:443:127.0.0.1 https://takip.karmobil.com/api/health; echo
echo BITTI
