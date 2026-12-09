# PHP-Fighter

Free, open-source, **portable** cross-platform alternative to XAMPP, Laragon, and WAMP.

## Features
- **Cross-Platform & Portable:** Works on **Windows**, **macOS**, and **Linux** inside a self-contained folder (`runtime/`, `data/`, `config/`, `logs/`, `public/`).
- **Apache & Nginx:** Switch cleanly between **Apache** (`mod_php` / `mod_proxy_fcgi`) and **Nginx** (supervised FastCGI / `php-fpm`).
- **Direct Official Downloads:** Fetch and install multiple **PHP** (`windows.php.net` on Windows, portable static PHP on macOS/Linux) and **MySQL** (`dev.mysql.com`) versions directly from inside the app.
- **Public Code Folder:** Dedicated `public/` folder (customizable) for PHP projects and WordPress.
- **Conflict-Free Configurable Ports:** Easily change HTTP, MySQL, and FastCGI ports with built-in port conflict checks.
- **Web Control Panel + CLI:** Built-in local Web UI plus full CLI commands.

## Documentation
Open [docs/index.html](docs/index.html) in any browser for the full visual HTML guide with screenshots, dashboard walkthrough, and CLI reference.

## Quick Start

### Run the Control Panel
- **Windows:** Double-click `phpfigher.exe` or `Start-PhpFigher.bat`
- **macOS:** Double-click `Start-PhpFigher.command`
- **Linux:** Run `./start-phpfigher.sh`

Or run from source:
```bash
dotnet run --project src/PhpFigher.App
# Opens control panel on http://127.0.0.1:9876
```

### Or use the CLI
```bash
# List official available versions
phpfigher list-remote php
phpfigher list-remote mysql

# Install runtimes directly
phpfigher install php 8.4 --variant nts
phpfigher install php 8.4 --variant ts
phpfigher install mysql 8.4
phpfigher install nginx
phpfigher install apache

# Configure ports & web server
phpfigher port http 8080
phpfigher port mysql 3307
phpfigher use nginx      # or: phpfigher use apache

# Start stack & initialize WordPress inside public/wordpress
phpfigher start
phpfigher wordpress init wordpress
```

## Portable Single-File Publish
```bash
dotnet publish src/PhpFigher.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/win-x64
dotnet publish src/PhpFigher.App -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true -o artifacts/osx-arm64
dotnet publish src/PhpFigher.App -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o artifacts/linux-x64
```

## License
MIT
