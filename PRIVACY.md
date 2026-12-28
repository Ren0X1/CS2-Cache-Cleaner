# Privacy Policy — RNX Cache Cleaner

_Last updated: December 6, 2026_

RNX Cache Cleaner ("the app") is a free Windows tool made by Ren0X1 for cleaning caches and optimizing CS2. This page explains what the app does with your data, including the optional Google Drive backup.

## Google Drive backup (optional)

The backup is **off by default**. If you turn it on and sign in with Google:

- The app asks only for the **`drive.file`** permission. With it, the app can **only see and manage the files it creates itself** — your other Google Drive files are never visible to it.
- It uploads ZIP copies of your Steam configuration (`Steam\userdata`) to a folder in **your own** Google Drive (by default *RNX Cache Cleaner Backups*), and deletes old copies made by the app (it keeps the last two days).
- The files go **directly from your PC to your Google Drive**. They are never sent to the developer or to any other server.
- The sign-in token is stored **only on your PC** in `%LOCALAPPDATA%\RNX Cache Cleaner\google`.

You can disconnect at any time from the app (**Backup → Disconnect**) or from your Google account at <https://myaccount.google.com/permissions>.

## Username and online service

The app asks for a username, which is stored on a server hosted by Supabase:

- **What is stored:** the username, the SHA-256 hash of a random key created on your PC (it proves the name is yours), the date it was registered and the date it was last used. No email, password, real name or hardware identifier.
- **IP address:** when you register or change the name, your IP address is stored for up to about one day, only to limit abuse. Supabase, as the hosting provider, also keeps its own technical request logs.
- **Keep-alive:** while the app is open it makes a minimal request every 3 hours so the server is not paused. The request does not include your username or key.
- The username and the key are kept in the Windows registry of your PC (`HKLM\SOFTWARE\RNX Cache Cleaner`).
- To have your username deleted, contact the developer (see below).

## Activation and administration (from 5.8.0)

The activation code is checked on the server, so an administrator can deactivate a computer:

- **What is stored with your username:** whether the computer is active or deactivated (and by whom: an administrator, or automatically), the activation date, the RNX version, a short description of the PC (Windows version and graphics card, for example "Windows 11 · RTX 3060") and the SHA-256 hash of a fingerprint of the computer. The fingerprint itself is a hash of the Windows installation ID; neither the ID nor the fingerprint is stored on the server, only the hash of the fingerprint, so a deactivated computer cannot simply register again.
- **Check:** when it starts and every 30 minutes while it is open, RNX asks the server whether the computer is still active. If it cannot connect for **30 days** (the administrator can choose 3, 7, 14 or 30), it is deactivated automatically and asks for the code again. Computers that go 30 days without connecting are also marked as deactivated on the server, and can come back with the code.
- **Administrators** see the list of users with the data above and their last connection. Everything an administrator does is recorded in a history only administrators can see.
- **Support logs:** your RNX log is only sent if you press **Send log to the admin** in Settings. It goes to the administrators with your optional message and is deleted after 30 days. Maximum 5 a day.
- **Notices** from the administrator are shown only inside the app, never as Windows notifications.
- Invitation codes are single-use; the server records which username used each one.

## Downloads with Prism (optional)

If you install Prism from **Tools → Downloads**, RNX downloads its installer from GitHub and checks its fingerprint. Prism is a separate program with its own [privacy statement](https://github.com/FortoGraphy/prism-download-manager); RNX only talks to it on your PC through its command-line helper and sends nothing about your downloads anywhere. To show where the browser extension is missing, RNX looks for the Prism and IDM extension folders in your browsers' profiles on your PC; nothing is read from inside them and nothing is sent.

## P2P rooms (optional)

If you create or join a room in the **P2P** tab:

- **What the server stores:** the room name and who created it (visible to other RNX users), a hash of a key derived from the password, and for each member their username, their address in the room, public IP address, local IP address, port and last connection time. A member's data is deleted on leaving, or within about 20 minutes of losing the connection. Rooms are deleted after 24 hours.
- **The password never leaves your PC.** The key that encrypts the room's traffic is derived from it on your PC and is not sent either.
- **The traffic does not go through the RNX server.** It travels encrypted between the members' PCs, sometimes through another member of the same room.
- **Other members of the room can find out your public IP address**, which is needed to connect directly.
- The first time, the app downloads [EasyTier](https://github.com/EasyTier/EasyTier) from GitHub. EasyTier contacts public STUN servers to find out how your connection reaches the internet, so those servers see your IP address.
- While you are in a room, the app asks your router to open one port (UPnP) and closes it when you leave.

## Everything else

- Apart from the online service described above, the app runs **locally**. It does not collect analytics or usage statistics.
- Its settings, log and local backups stay in `%LOCALAPPDATA%\RNX Cache Cleaner` on your PC.
- Network requests it makes: GitHub (to check for and download updates), Supabase (username, activation check, notices, support logs you choose to send, and keep-alive), Valve's public Steam API (the list of CS2 server locations) and, only if you enable the backup, Google (sign-in and Drive).

## Google API Services User Data Policy

The app's use of information received from Google APIs adheres to the [Google API Services User Data Policy](https://developers.google.com/terms/api-services-user-data-policy), including the Limited Use requirements. Google user data is used only to provide the backup feature to you and is never transferred, sold or used for advertising.

## Contact

Questions: open an issue at <https://github.com/Ren0X1/CS2-Cache-Cleaner/issues> or contact **ren0x1** on Discord.

---

### Resumen en español

La copia de seguridad en Google Drive es opcional y está desactivada por defecto. Solo usa el permiso `drive.file`: la app únicamente ve los archivos que crea ella misma, sube los ZIP de tu configuración de Steam a **tu propio** Drive y nada pasa por servidores del desarrollador. El token de sesión se queda en tu PC. Puedes desconectarla desde la app o en <https://myaccount.google.com/permissions>. La app no recoge estadísticas de uso. El nombre de usuario se guarda en un servidor de Supabase junto con el hash de una clave aleatoria de tu PC y las fechas de registro y último uso; la IP se guarda alrededor de un día como máximo al registrar el nombre, solo para evitar abusos. Mientras la app está abierta hace una consulta mínima cada 3 horas, sin tu nombre ni tu clave. En las salas P2P el servidor guarda la sala (24 horas) y la IP y el puerto de cada miembro mientras está dentro; la contraseña no sale de tu PC, el tráfico va cifrado entre los PCs y los demás miembros pueden conocer tu IP pública. Desde la 5.8.0 el código de activación se comprueba en el servidor: se guarda si el equipo está activo o dado de baja, la fecha de activación, la versión de RNX, una descripción corta del PC (Windows y gráfica) y el hash de una huella del equipo (nunca el identificador de Windows). RNX lo comprueba al abrirse y cada 30 minutos; tras 30 días sin conexión el equipo se da de baja solo y pide el código otra vez. Los admins ven la lista de usuarios y todo lo que hacen queda en un historial. Tu log solo se envía si pulsas «Enviar log al admin» y se borra a los 30 días. Los avisos del admin solo salen dentro de la app. Para borrar tu usuario, contacta con el desarrollador.
