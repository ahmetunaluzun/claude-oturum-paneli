# Testler için sahte `claude auth login`: giriş adresini yazar, yapıştırılan kodu bekler, kodu SAHTE_GIRIS_KOD dosyasına yazıp çıkar.
# SAHTE_GIRIS_ADRES ile adres değiştirilir (izinsiz sunucu testi).
import os
import sys

sys.stdout.reconfigure(newline="\n")
print("Opening browser to sign in…", flush=True)
print("If the browser didn't open, visit: " + os.environ.get("SAHTE_GIRIS_ADRES", "https://claude.ai/oauth/authorize?code=true&state=abc"), flush=True)
print("Paste code here if prompted > ", flush=True)
kod = sys.stdin.readline().strip()
with open(os.environ["SAHTE_GIRIS_KOD"], "w", encoding="utf-8") as f:
    f.write(kod)
