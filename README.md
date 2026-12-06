# Carlucci'sHome

Gestione documenti personali. Un solo `CarlucciHome/Web/index.html` per tutte le versioni.

## iPhone / iPad — PWA (consigliata)

L'app web è una PWA completa: non scade mai, si aggiorna da sola e funziona anche offline.

- **Pubblicazione:** Netlify legge `netlify.toml` e pubblica `CarlucciHome/Web` a ogni push su `main`.
- **Installazione:** apri il sito in Safari → Condividi → **Aggiungi alla schermata Home**.
- Sull'iPhone fa le stesse cose dell'app nativa: Face ID / Touch ID (con una passkey), blocco quando esci,
  anteprima degli allegati, salvataggio e condivisione dei file, stampa.
- I documenti restano solo sul telefono (IndexedDB). Per passare dall'app nativa alla PWA:
  nell'app nativa **Backup e ripristino → Salva backup ora**, poi nella PWA **Carica backup da file**.

## iPhone — app nativa (Sideloadly)

- Ogni push su `main` compila l'IPA su GitHub Actions e la pubblica nelle **Releases**.
- Installa `CarlucciHome.ipa` con **Sideloadly** (Apple ID gratuito: va rinnovata ogni 7 giorni).

## Windows

Cartella `windows/`, compilata dal workflow `windows.yml`.

Per aggiornare l'app: modifica `CarlucciHome/Web/index.html` e fai push.
