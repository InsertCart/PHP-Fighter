# PHP-Fighter Roadmap

Planned features for upcoming releases to make PHP-Fighter the fastest, cleanest local and server-ready PHP/MySQL environment.

## v1.1 — Local HTTPS, Auto-Hosts & WordPress Productivity
- [ ] **1-Click Local SSL / HTTPS:** Generate a trusted local CA and automatic per-domain TLS certificates for both Apache (`httpd-ssl.conf`) and Nginx (`listen <httpsPort> ssl`).
- [ ] **Automatic `hosts` File Manager:** Toggle `.test` / `.local` domains in the OS `hosts` file automatically when adding or removing a Virtual Host.
- [ ] **Visual PHP Extension Toggles:** Enable or disable extensions (`xdebug`, `opcache`, `imagick`, `redis`, `soap`, etc.) per PHP version directly from the dashboard.
- [ ] **Database Backup & Restore:** One-click `.sql` export and import for any database directly in **Databases & WordPress**.

## v1.2 — Simultaneous Multi-PHP & Developer Tools
- [ ] **Per-Site Simultaneous PHP Versions:** Run multiple PHP FastCGI / `php-fpm` pools at once (e.g., PHP 7.4 for a legacy site and PHP 8.4 for a new WordPress site).
- [ ] **1-Click Composer & WP-CLI:** Download and run `composer` and `wp` scoped to the active PHP version without polluting global `PATH`.
- [ ] **Mailpit Integration:** Built-in local SMTP email catcher (`localhost:8025`) to inspect WordPress & PHP `mail()` output locally.
- [ ] **Optional Runtimes:** Add official downloads for **MariaDB** and **Redis**.
- [ ] **Public Share / Tunnel:** One-click preview link (Cloudflare Tunnel / ngrok) to share a local site for client review.

## v1.3 — Native Desktop Tray & Production Server Mode
- [ ] **Native Desktop Window & System Tray:** Lightweight cross-platform desktop wrapper with tray quick-controls (Start/Stop/Switch PHP/Open Site).
- [ ] **Production Server Hosting Mode:**
  - Automated **Let's Encrypt (ACME)** SSL certificates for public domains
  - Hardened `php.ini-production` & OPcache tuning
  - Control Panel authentication & IP restriction for `/phpmyadmin/`
  - `systemd` (Linux) and Windows Service auto-start on boot
