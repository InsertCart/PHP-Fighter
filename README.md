<div align="center">

<img src="docs/logo.png" alt="PHP-Fighter Logo" width="140" />

# PHP-Fighter

**Free, Open-Source, Portable Alternative to XAMPP, Laragon, WAMP & MAMP**

Run **Apache or Nginx**, **any PHP version**, **MySQL**, **WordPress**, and **phpMyAdmin** on **Windows, macOS, and Linux** — with zero system clutter and one-click port conflict protection.

<p>
  <img src="https://img.shields.io/badge/PHP-777BB4?style=for-the-badge&logo=php&logoColor=white" alt="PHP" />
  <img src="https://img.shields.io/badge/MySQL-4479A1?style=for-the-badge&logo=mysql&logoColor=white" alt="MySQL" />
  <img src="https://img.shields.io/badge/Apache-D22128?style=for-the-badge&logo=apache&logoColor=white" alt="Apache" />
  <img src="https://img.shields.io/badge/Nginx-009639?style=for-the-badge&logo=nginx&logoColor=white" alt="Nginx" />
  <img src="https://img.shields.io/badge/WordPress-21759B?style=for-the-badge&logo=wordpress&logoColor=white" alt="WordPress" />
  <img src="https://img.shields.io/badge/phpMyAdmin-6C78AF?style=for-the-badge&logo=phpmyadmin&logoColor=white" alt="phpMyAdmin" />
  <img src="https://img.shields.io/badge/.NET%208-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8" />
</p>

<p>
  <img src="https://img.shields.io/badge/Platform-Windows%20%7C%20macOS%20%7C%20Linux-2563eb?style=flat-square" alt="Windows macOS Linux" />
  <img src="https://img.shields.io/badge/License-MIT-16a34a?style=flat-square" alt="MIT License" />
  <a href="https://github.com/InsertCart/PHP-Fighter/releases/latest"><img src="https://img.shields.io/github/v/release/InsertCart/PHP-Fighter?style=flat-square&color=2563eb" alt="Latest Release" /></a>
  <a href="docs/index.html"><img src="https://img.shields.io/badge/Docs-HTML%20User%20Guide-0284c7?style=flat-square" alt="HTML Documentation" /></a>
</p>

<br />

<img src="docs/screenshots/00-desktop-gui.png" alt="PHP-Fighter Windows Desktop Control Panel" width="760" />

<br />

<img src="docs/screenshots/01-overview.png" alt="PHP-Fighter Web Dashboard Overview" width="860" />

</div>

---

## Why PHP-Fighter? (Better & Easier Alternative to XAMPP, Laragon, WAMP)

Traditional local server bundles like **XAMPP**, **WAMP**, and **MAMP** lock you into a single PHP/MySQL version, break easily with port `80` / `3306` conflicts, or limit you to Windows only (like **Laragon** and **WAMP**).

**PHP-Fighter** solves those daily headaches:

| Feature | PHP-Fighter | XAMPP | WAMP | Laragon |
| :--- | :---: | :---: | :---: | :---: |
| **100% Free & Open Source (MIT)** | ✅ | ✅ | ✅ | Free tier limited |
| **Windows, macOS & Linux** | ✅ | ✅ | ❌ Windows only | ❌ Windows only |
| **Download Any Official PHP / MySQL Version Inside App** | ✅ | ❌ Fixed bundle | Add-ons | Manual ZIPs |
| **Switch Apache ↔ Nginx Anytime** | ✅ | ❌ Apache only | ❌ Apache only | ✅ |
| **Built-in Port Conflict Detection & Auto-Fix** | ✅ | ❌ Manual `.conf` | ❌ Manual `.conf` | Manual |
| **Portable Folder (Zero Registry / Global PATH Mess)** | ✅ | Partial | ❌ | ✅ |
| **1-Click WordPress & phpMyAdmin Setup** | ✅ | ❌ Manual | ❌ Manual | ✅ |

---

## Easy Install Guide (Download & Click)

No complicated installers, no registry edits, and no interfering with existing software.

### 1. Windows
1. Download or clone this repository (or grab the portable release folder).
2. Double-click **`phpfigher.exe`** (or **`Start-PhpFigher.bat`**).
3. The **PHP-Fighter Desktop Control Panel** opens with **System Tray** support (closing `X` minimizes to the tray so your servers keep running safely). Click **Web Panel** anytime to open the browser dashboard at **`http://127.0.0.1:9876/`**.
4. Use **Versions & Ports** in the Web Panel to download **PHP**, **MySQL**, and **Nginx/Apache**, then click **Start All** and visit **`http://localhost/`** directly (port `80` by default on Windows). *(For terminal automation, use **`phpfigher-cli.exe`**.)*

> **Note:** On Windows, official PHP and Apache builds require the [Microsoft Visual C++ Redistributable (x64)](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist). PHP-Fighter automatically checks for it and warns you in the header if missing.

### 2. macOS
1. Open the downloaded folder in Terminal once to make the launcher executable:
   ```bash
   chmod +x Start-PhpFigher.command
   ```
2. Double-click **`Start-PhpFigher.command`** (or run `./phpfigher` if using a published binary).
3. Your browser opens at **`http://127.0.0.1:9876/`**.
4. Install **PHP** (portable static build) and **MySQL** directly from the **Versions & Ports** tab. *(Ensure `nginx` or `httpd` is installed via Homebrew if not placing binaries in `runtime/`.)*

### 3. Linux
1. Make the launcher executable and start the control panel:
   ```bash
   chmod +x start-phpfigher.sh
   ./start-phpfigher.sh
   ```
2. Open **`http://127.0.0.1:9876/`** in your browser.
3. Install **PHP** (portable static build) and **MySQL** directly from **Versions & Ports**. *(System `nginx` or `apache2` is auto-detected if installed via `apt` / `dnf`.)*

### Run from Source (Requires .NET 8 SDK)
```bash
git clone https://github.com/InsertCart/PHP-Fighter.git
cd PHP-Fighter
dotnet run --project src/PhpFigher.App
```

---

## How PHP-Fighter Works (Architecture & Flow)

```mermaid
flowchart LR
    UI["Web Control Panel (127.0.0.1:9876) & CLI"] --> Web["Apache or Nginx (Custom HTTP Port, e.g. 8080)"]
    UI --> DB["MySQL (Custom Port, e.g. 3307)"]
    Web --> PHP["PHP (mod_php / FastCGI / php-fpm)"]
    PHP --> Public["public/ Folder (PHP & WordPress Sites)"]
    PHP --> PMA["/phpmyadmin/ (Built-in DB UI)"]
    PHP --> DB
    DB --> Data["data/mysql/<version>/ (Persistent Storage)"]
```

### Quick Setup Flow
```mermaid
flowchart TD
    A["1. Launch Control Panel (Double-Click)"] --> B["2. Download PHP, MySQL & Apache/Nginx"]
    B --> C["3. Set Free Ports (8080 / 3307) & Web Server"]
    C --> D["4. Click Start All or Start Individual Services"]
    D --> E["5. Drop Code in public/ or 1-Click Install WordPress"]
```

---

## Portable Directory Structure

All binaries, databases, configuration files, logs, and website code live inside one self-contained folder:

```text
PHP-Fighter/
├── phpfigher.exe            # Portable Control Panel + CLI binary
├── Start-PhpFigher.bat      # Windows double-click launcher
├── Start-PhpFigher.command  # macOS double-click launcher
├── start-phpfigher.sh       # Linux launcher
├── runtime/                 # Downloaded PHP, MySQL, Apache, Nginx & phpMyAdmin
├── data/mysql/<version>/    # Persistent databases (preserved across binary upgrades)
├── config/                  # stack.json + generated php.ini, my.ini, nginx.conf, httpd.conf
├── logs/                    # Service error/access logs & PID files
└── public/                  # Your website root (PHP apps & WordPress sites)
```

---

## Key Features & Documentation

- **Full Visual HTML Documentation:** Open **[docs/index.html](docs/index.html)** in any browser for screenshots of every tab, detailed walkthroughs, and full CLI docs.
- **Official Binary Downloads:**
  - **PHP:** `windows.php.net` (with SHA256 verification + archive versions on Windows) and `dl.static-php.dev` on macOS/Linux.
  - **MySQL:** `endoflife.date` + `cdn.mysql.com` / `downloads.mysql.com` archives.
  - **Nginx & Apache:** Official Windows builds from `nginx.org` and `apachelounge.com`, plus native fallback on macOS/Linux.
- **WordPress & Database Tools:**
  - **1-Click WordPress Installer:** Resolves the latest release from `api.wordpress.org`, extracts into `public/<site>`, creates the database, and generates `wp-config.php`.
  - **Databases & Access Control:** Create/drop databases, set or update the MySQL `root` password, create scoped MySQL users (`user@host`), and open **phpMyAdmin** at `/phpmyadmin/`.

---

## CLI Quick Reference

```bash
phpfigher                                   # Launch Web Control Panel (http://127.0.0.1:9876)
phpfigher list-remote php --archives        # Browse all official PHP versions
phpfigher install php 8.4 --variant nts     # Download & activate PHP 8.4 NTS
phpfigher install mysql 8.4                 # Download & activate MySQL 8.4 LTS
phpfigher use nginx                         # Switch between nginx and apache
phpfigher port http 8080                    # Change HTTP port to avoid conflicts
phpfigher port mysql 3307                   # Change MySQL port to avoid conflicts
phpfigher start                             # Start Web Server, PHP, and MySQL
phpfigher start mysql                       # Start/stop a single service
phpfigher wordpress init mysite             # Install WordPress into public/mysite
phpfigher phpmyadmin install                # Install phpMyAdmin at /phpmyadmin/
```

---

## Troubleshooting & Diagnostics

| Issue | Likely Cause | Fix |
| :--- | :--- | :--- |
| **Port already in use (`80`, `8080`, `3306`)** | XAMPP, IIS, Docker, or another MySQL instance is already bound to that port. | Open **Versions & Ports** → click **Auto-Fix Conflicts** (or pick `8080`/`3307`) → **Apply Configuration**. |
| **Apache or PHP won't start on Windows** | Missing Visual C++ Redistributable (`vcruntime140.dll`). | Install [VC++ Redistributable x64](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist) and restart the service. |
| **Control panel shows "Disconnected"** | Background `phpfigher` app was closed. | Double-click `phpfigher.exe` / `Start-PhpFigher.bat`; the browser reconnects automatically. |
| **WordPress fails to connect to DB** | MySQL is stopped or root password changed after `wp-config.php` was generated. | Start **MySQL** in **Overview**, and ensure `DB_HOST` (`127.0.0.1:<mysqlPort>`) and `DB_PASSWORD` in `wp-config.php` match **Databases & WordPress**. |
| **502 Bad Gateway on Nginx** | PHP FastCGI service is stopped. | Start **PHP FastCGI** in **Overview** or click **Restart** on Nginx, and check `php-error.log` / `nginx-error.log` in the **Logs** tab. |

---

## Building Portable Single-File Releases

```bash
dotnet publish src/PhpFigher.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/win-x64
dotnet publish src/PhpFigher.App -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true -o artifacts/osx-arm64
dotnet publish src/PhpFigher.App -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o artifacts/linux-x64
```

## Roadmap (Upcoming Versions)

See **[ROADMAP.md](ROADMAP.md)** for the full upcoming TO-DO list, including:
- **v1.1:** 1-click Local HTTPS/SSL, automatic OS `hosts` file manager, visual PHP extension toggles (`xdebug`, `opcache`, `redis`), and `.sql` database backup/restore.
- **v1.2:** Simultaneous per-site PHP versions, **Composer** & **WP-CLI**, **Mailpit** local email catcher, **MariaDB** / **Redis**, and 1-click preview tunnels.
- **v1.3:** Native desktop window & system tray app, plus optional **Production Server Mode** (Let's Encrypt SSL, `systemd` / Windows Service auto-start, and Control Panel login).

## License

Released under the [MIT License](LICENSE).
