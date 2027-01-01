# Mnemos: accesso privato dal telefono

Il backend resta locale. Tailscale Serve inoltra HTTPS dalla porta 8451 alla porta locale dell'applicazione; la configurazione del proxy è gestita dal progetto Apollo. Usare Serve limitato alla tailnet e mantenere Funnel disattivato.

La configurazione del computer è in `src/Mnemos/appsettings.Local.json`, escluso da Git. Conservare le eventuali connessioni e altre proprietà esistenti, aggiungendo:

```json
{
  "Apollo": {
    "Url": "http://localhost:5050",
    "InternalUrl": "http://127.0.0.1:5050",
    "RemoteUrl": "https://apollo.NOME-TAILNET.ts.net"
  },
  "RemoteAccess": { "Origin": "https://apollo.NOME-TAILNET.ts.net:8451" }
}
```

Il login e i link account/utenti/ritorno usano Apollo locale quando si entra da localhost, e Apollo remoto quando si entra tramite Tailscale. Le comunicazioni server-server rimangono su `InternalUrl`. Il percorso `/apollo` è il link di ritorno in entrambi i casi. La connessione è riconosciuta HTTPS soltanto per l'origine configurata e le richieste loopback con l'identità inserita da Tailscale Serve.

Dopo un cambio della configurazione, riavviare l'applicazione tramite il launcher. Il PC deve essere acceso, il programma avviato e il telefono connesso a Tailscale. Il manifest PWA continua a riferirsi alla radice della propria origine HTTPS.

Verifica mirata senza database né dati applicativi:

```powershell
dotnet build tests/RemoteAccess/RemoteAccess.csproj --artifacts-path .local/tailscale-tests
dotnet .local/tailscale-tests/bin/RemoteAccess/debug/RemoteAccess.dll
```
