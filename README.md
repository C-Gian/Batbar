# batbar

Programma personale per Windows 10/11 che mostra nella barra delle applicazioni la batteria dei dispositivi wireless.
Requisiti, vincoli e roadmap: [`docs/batbar-contesto.md`](docs/batbar-contesto.md).

## Requisiti
- Windows 10 o 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (verifica con `dotnet --version`)

## Fase 0: verifica dispositivi
Collega e accendi i tuoi dispositivi wireless, poi dalla cartella della repo:

```
dotnet run --project src/Batbar.Probe
```

Il programma elenca i dispositivi e la batteria che riesce a leggere, in tre sezioni:
1. batteria già nota a Windows (la stessa di Impostazioni > Bluetooth);
2. dispositivi Bluetooth classici associati e se sono connessi;
3. dispositivi Bluetooth LE associati, con lettura diretta della batteria (GATT).

## Struttura
```
Batbar.sln
docs/batbar-contesto.md      contesto del progetto (fonte di verità)
src/Batbar.Probe/            fase 0: programma da console di verifica
```
