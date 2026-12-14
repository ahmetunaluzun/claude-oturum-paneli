# Testler için sahte `codex login --device-auth` ve `agy login --no-browser`.
# codex: renk kodlu adres + cihaz kodu yazar, SAHTE_CLI_BEKLE dosyası oluşana kadar bekler.
# agy: adresi yazar, yapıştırılan yetki kodunu SAHTE_CLI_KOD dosyasına yazıp çıkar.
# SAHTE_CLI_ADRES ile adres değiştirilir (izinsiz sunucu testi). İlk argüman çağıran aracın adı.
import os
import sys
import time

sys.stdout.reconfigure(newline="\n")
arac = sys.argv[1]
with open(os.environ["SAHTE_CLI_ARGS_" + arac.upper()], "w", encoding="utf-8") as f:
    f.write(" ".join(sys.argv[2:]))
if arac == "codex":
    adres = os.environ.get("SAHTE_CLI_ADRES", "https://auth.openai.com/codex/device")
    print("Follow these steps to sign in with ChatGPT using device code authorization:", flush=True)
    print("1. Open this link in your browser and sign in\n   \x1b[94m" + adres + "\x1b[0m", flush=True)
    print("2. Enter this one-time code\n   \x1b[94mAB12-CD345\x1b[0m", flush=True)
    for _ in range(200):
        if os.path.exists(os.environ["SAHTE_CLI_BEKLE"]):
            break
        time.sleep(0.1)
else:
    print("Open this URL: " + os.environ.get("SAHTE_CLI_ADRES", "https://accounts.google.com/o/oauth2/v2/auth?client_id=x"), flush=True)
    print("Enter the authorization code: ", flush=True)
    kod = sys.stdin.readline().strip()
    with open(os.environ["SAHTE_CLI_KOD"], "w", encoding="utf-8") as f:
        f.write(kod)
