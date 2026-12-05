# batbar — Contesto del progetto

## Cos'è
Programma personale per Windows che mostra **dentro la barra delle applicazioni** il livello di batteria dei dispositivi wireless collegati al PC (mouse, tastiere, cuffie, controller…).
Nasce per sostituire Bluetooth Battery Monitor, che gratis gestisce un solo dispositivo. È un progetto per uso personale: niente distribuzione pubblica, niente licenze, niente account.

## Sistema operativo
- PC principale: **Windows 10**.
- Obiettivo: funzionare sia su **Windows 10** che su **Windows 11**.

## Requisiti funzionali

### Visualizzazione nella barra delle applicazioni
- Il widget è **incorporato nella taskbar**, nello spazio a sinistra dell'area di notifica (icone vicino all'orologio), come fanno TrafficMonitor e Bluetooth Battery Monitor.
- Un **rettangolo per dispositivo**, affiancati orizzontalmente.
- Layout di ogni rettangolo:
  ```
  ┌───────────────────┐
  │        │ [▮▮▮▯]   │
  │ ICONA  │          │
  │        │   78%    │
  └───────────────────┘
  ```
  - **Sinistra**: icona del tipo di dispositivo (mouse, tastiera, cuffie, controller, generico).
  - **Destra in alto**: icona batteria riempita in proporzione alla carica, colorata in base alla carica.
  - **Destra in basso**: percentuale, con il testo colorato in base alla carica.
- Colori di default (soglie configurabili):
  - > 50% → verde
  - 21–50% → giallo/arancio
  - ≤ 20% → rosso
- Deve adattarsi a: tema chiaro/scuro della taskbar, scala DPI (100%, 125%, 150%…), altezza della taskbar.
- Dispositivo collegato ma batteria non leggibile → mostra "?" invece della percentuale.

### Menu al clic
Cliccando su un rettangolo si apre un menu per quel dispositivo. Opzioni iniziali (lista estendibile):
- Rinomina dispositivo (nome personalizzato)
- Cambia icona
- Nascondi questo dispositivo
- Notifica di batteria bassa (on/off + soglia)
- Aggiorna ora
- Impostazioni generali (soglie colori, intervallo di aggiornamento, avvio automatico)
- Esci

### Avvio automatico
- Si avvia da solo all'accensione del PC (chiave di registro `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, senza bisogno di permessi da amministratore).
- Attivabile/disattivabile dal menu.

### Ripiego (fallback)
- Se l'incorporamento nella taskbar fallisce (es. dopo un aggiornamento di Windows 11), il programma mostra **un'icona per dispositivo nell'area di notifica** (batteria colorata con il numero), così resta utilizzabile.

## Vincoli tecnici noti
1. **Nessuna API ufficiale** per mettere contenuti personalizzati nella taskbar. La tecnica usata dai programmi esistenti: creare una finestra senza bordi e renderla "figlia" della taskbar (Win32 `SetParent` sulla finestra `Shell_TrayWnd`), poi ricavarle spazio.
   - **Windows 10**: tecnica stabile (si restringe l'area dei pulsanti dei programmi).
   - **Windows 11**: taskbar riscritta; si posiziona la finestra nello spazio libero. Più fragile, può rompersi con gli aggiornamenti → va isolata in un modulo separato e trattata come la parte delicata del progetto.
   - Riferimento open source da studiare: **TrafficMonitor** (GitHub: `zhongyang219/TrafficMonitor`), che lo fa su entrambi i sistemi.
2. **Non tutti i dispositivi comunicano la batteria a Windows**:
   - Bluetooth Low Energy (servizio GATT Battery 0x180F) → di solito sì.
   - Bluetooth classico (es. cuffie) → spesso sì, tramite una proprietà del dispositivo esposta da Windows.
   - Dispositivi con ricevitore USB proprietario (Logitech Unifying/Lightspeed, molte cuffie gaming) → Windows non li vede come Bluetooth; la batteria si legge parlando direttamente al ricevitore con il protocollo della marca.
     - **Logitech**: protocollo **HID++ 2.0** (feature batteria 0x1000 / 0x1001 / 0x1004). È il **caso principale**, perché i dispositivi di Gian sono Logitech.
     - Riferimenti open source: **LGSTrayBattery** (C#, Windows), **Solaar** (mouse/tastiere), **HeadsetControl** (cuffie).

## Stack proposto
- **C# / .NET 8**, app desktop Windows (target `net8.0-windows10.0.19041.0` per accedere alle API WinRT di Windows).
- Lettura batteria: **HID++ Logitech** tramite i ricevitori USB (caso principale); API WinRT `Windows.Devices.Bluetooth` / `Windows.Devices.Enumeration` + proprietà PnP per eventuali dispositivi Bluetooth.
- Disegno del widget: finestra Win32 personalizzata (interop con `user32.dll`), disegno manuale di icone e batteria.
- Impostazioni salvate in JSON in `%AppData%\batbar\settings.json`.
- Editor: Visual Studio / VS Code.

## Roadmap
0. **Verifica dispositivi**: piccolo programma da console che elenca i dispositivi collegati e la batteria letta. Serve a capire subito quali dispositivi funzionano.
1. **Widget nella taskbar su Windows 10** con dati reali.
2. **Menu, impostazioni, avvio automatico**.
3. **Ripiego con icone nell'area di notifica**.
4. **Supporto Windows 11**.
5. Extra: notifiche batteria bassa, storico della carica, altro da decidere.

## I miei dispositivi
- Mouse Logitech (modello da confermare), ricevitore USB.
- Cuffie Logitech (modello da confermare), ricevitore USB.
- Il PC fisso non ha Bluetooth: tutti i dispositivi passano da ricevitori USB.
