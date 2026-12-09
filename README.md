# Cookie Cleaner

Piccolo programma per Windows che cancella i cookie di **Google Chrome** e **Microsoft Edge** a intervalli regolari (di base ogni 24 ore).

## Come si usa

1. Scarica `CookieCleaner.exe` dalla pagina [Releases](../../releases) e mettilo in una cartella fissa (per esempio Documenti).
2. Fai doppio clic: si apre la finestra con le impostazioni e il registro.
3. Spunta **Avvia con Windows**.
4. Chiudi la finestra: il programma resta attivo con un'icona a biscotto vicino all'orologio.

Al primo avvio Windows potrebbe mostrare "Windows ha protetto il PC" perché l'eseguibile non è firmato: clicca **Ulteriori informazioni** → **Esegui comunque**.

## Cosa fa

- Ogni 10 minuti controlla se è passato l'intervallo scelto dall'ultima pulizia.
- Cancella i file dei cookie di tutti i profili di Chrome ed Edge (`Default`, `Profile N`, `Guest Profile`).
- Se un browser è aperto i file sono bloccati: riprova da solo finché non riesce.
- Pulsante **Pulisci adesso** per una pulizia immediata.
- All'avvio di Windows parte nascosto (`--background`). Se lo lanci di nuovo mentre è già attivo, riapre la finestra.

Impostazioni e registro: `%LOCALAPPDATA%\CookieCleaner\`

## Requisiti

Windows 10 o 11 (usa .NET Framework 4.x, già incluso in Windows).

## Compilare dal sorgente

Con il compilatore C# di .NET Framework (su Windows):

```
csc -target:winexe -out:CookieCleaner.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll CookieCleaner.cs
```

Oppure con Mono:

```
mcs -codepage:utf8 -target:winexe -sdk:4.5 -r:System.Windows.Forms.dll -r:System.Drawing.dll -out:CookieCleaner.exe CookieCleaner.cs
```
