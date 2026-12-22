sudo apt update
sudo apt install -y wget apt-transport-https

wget https://packages.microsoft.com/config/ubuntu/22.04/packages-microsoft-prod.deb
sudo dpkg -i packages-microsoft-prod.deb
sudo apt update

sudo apt install -y dotnet-runtime-11.0
sudo apt install -y aspnetcore-runtime-11.0

APP_NAME="lin-cloud-caddy"
APP_DLL="LIN.Cloud.Caddy.dll"
APP_DIR="/var/www/api/publish"
APP_PORT=7059
SERVICE_USER="www-data"

echo "Instalando servicio $APP_NAME..."

sudo mkdir -p $APP_DIR

sudo chown -R $SERVICE_USER:$SERVICE_USER $APP_DIR

sudo tee /etc/systemd/system/$APP_NAME.service > /dev/null <<EOF
[Unit]
Description=LIN Cloud Caddy API
After=network.target

[Service]
WorkingDirectory=$APP_DIR
ExecStart=/usr/bin/dotnet $APP_DIR/$APP_DLL
Restart=always
RestartSec=5
User=$SERVICE_USER

Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=ASPNETCORE_URLS=http://0.0.0.0:$APP_PORT

SyslogIdentifier=$APP_NAME

[Install]
WantedBy=multi-user.target
EOF

sudo systemctl daemon-reload

sudo systemctl enable $APP_NAME
sudo systemctl start $APP_NAME

echo "Servicio $APP_NAME instalado y ejecutándose"
echo "Logs: journalctl -u $APP_NAME -f"

systemctl status lin-cloud-caddy

systemctl restart lin-cloud-caddy.service

sudo ufw allow $APP_PORT
