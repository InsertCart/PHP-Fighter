# PHP-Fighter: A Free, Open-Source Portable Alternative to XAMPP, Laragon & WAMP

![PHP-Fighter Logo](https://raw.githubusercontent.com/InsertCart/PHP-Fighter/main/docs/logo.png)

If you build PHP websites or WordPress projects locally, you have probably run into port conflicts on `80` or `3306`, stuck PHP versions, or clunky installers that modify your system environment. **PHP-Fighter** is a free, open-source, portable local web stack built for **Windows, macOS, and Linux** that lets you download official PHP and MySQL versions, switch between **Apache** and **Nginx**, customize ports, and launch WordPress or phpMyAdmin in minutes.

![PHP-Fighter Overview Dashboard](https://raw.githubusercontent.com/InsertCart/PHP-Fighter/main/docs/screenshots/01-overview.png)

## Why Developers Switch to PHP-Fighter

Unlike traditional local server bundles that lock you into one setup or one operating system, PHP-Fighter keeps everything self-contained inside a single portable folder (`runtime/`, `data/`, `config/`, `logs/`, and `public/`).

| Feature | PHP-Fighter | XAMPP | WAMP | Laragon |
| :--- | :---: | :---: | :---: | :---: |
| Open-Source & Free (MIT) | Yes | Yes | Yes | Free tier limited |
| Windows, macOS & Linux | Yes | Yes | Windows only | Windows only |
| Download Any Official PHP & MySQL Version Inside App | Yes | No | Add-ons | Manual ZIPs |
| Switch Apache & Nginx Anytime | Yes | Apache only | Apache only | Yes |
| Built-in Port Conflict Detection & Auto-Fix | Yes | Manual | Manual | Manual |
| Per-Version `php.ini` & VHost Editor | Yes | Manual | Manual | Manual |
| 1-Click WordPress & phpMyAdmin | Yes | Manual | Manual | Yes |

## Key Features at a Glance

### 1. Switch Between Apache and Nginx Effortlessly

Run your local projects on **Apache** (`mod_php` or FastCGI) or **Nginx** (FastCGI / `php-fpm`) without rebuilding your machine. Switch servers, pick your PHP or MySQL version, and change HTTP (`8080`), MySQL (`3307`), or FastCGI (`9000`) ports directly from the browser dashboard or CLI.

![PHP-Fighter Versions and Ports](https://raw.githubusercontent.com/InsertCart/PHP-Fighter/main/docs/screenshots/02-versions-ports.png)

### 2. Built-in WordPress, MySQL & phpMyAdmin Management

Stop wrestling with manual database setup. From the **Databases & WordPress** tab, you can view, create, and drop MySQL databases, update the `root` password, create scoped database users, install the latest official **WordPress** release straight into `public/`, and launch **phpMyAdmin** at `/phpmyadmin/`.

![PHP-Fighter Databases and WordPress](https://raw.githubusercontent.com/InsertCart/PHP-Fighter/main/docs/screenshots/03-databases-wordpress.png)

### 3. Direct Config & Virtual Host Editing

Need to tweak `upload_max_filesize` in `php.ini` or add a custom local domain in `httpd-vhosts.conf` / `nginx-vhosts.conf`? Each installed PHP version keeps its own `php.ini` preserved across restarts, and you can edit configs directly in the dashboard or open their exact folder location in one click.

## Supported Platforms & Launchers

| Platform | How to Start |
| :--- | :--- |
| Windows | Double-click `phpfigher.exe` or `Start-PhpFigher.bat` |
| macOS | Run `chmod +x Start-PhpFigher.command` and double-click it |
| Linux | Run `chmod +x start-phpfigher.sh && ./start-phpfigher.sh` |
| From Source | `dotnet run --project src/PhpFigher.App` |

## Get PHP-Fighter (Free & MIT Licensed)

PHP-Fighter is open-source under the MIT License. Download the source, explore the documentation, or contribute on GitHub:

- **GitHub Repository:** https://github.com/InsertCart/PHP-Fighter
- **License:** MIT
