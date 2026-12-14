# Testler için sahte `gh auth login --web`: tek seferlik kodu ve cihaz adresini yazar, SAHTE_GH_BEKLE dosyası oluşana kadar bekler, çıkış 0.
import os
import sys
import time

sys.stdout.reconfigure(newline="\n")
with open(os.environ["SAHTE_GH_ARGS"], "w", encoding="utf-8") as f:
    f.write(" ".join(sys.argv[1:]))
print("! First copy your one-time code: WXYZ-1234", flush=True)
print("Open this URL to continue in your web browser: " + os.environ.get("SAHTE_GH_ADRES", "https://github.com/login/device"), flush=True)
for _ in range(200):
    if os.path.exists(os.environ["SAHTE_GH_BEKLE"]):
        break
    time.sleep(0.1)
