"""Son oturumlar toplama testi için uydurma konuşma kayıtları (tools/son_oturumlar_test.sh kurar).

Kullanım: py -3.13 tools/son_oturumlar_ortam.py <claude klasörü>
<claude klasörü>\\projects\\<proje>\\<guid>.jsonl dosyaları yazılır, değiştirilme zamanı "şimdi - N dakika" yapılır.
Beklenen /api/recent (en yeni üstte, en fazla 40 satır):
  A1 (C:\\Demo\\Soru, "Talimat dosyasını oku ve uygula")  older: A2..A6 (A6 klasörü küçük harf + sonda \\)
  B1 (C:\\Demo\\Yayin, aynı başlık)                        ayrı satır: klasör farklı
  AX (C:\\Demo\\Soru, "Başka iş")                          older: AY (sınır dolduktan sonra gelen eski kopya)
  P1 (C:\\Demo\\Yayin, ai-title "Panel işi")               older: P2 (ilk mesajı farklı, ai-title aynı)
  H  ("Başlıkta <b>kalın</b> etiket", kaçış denetimi; < ile başlayan mesaj sistem eki sayılır)
  D01..D35 ayrı başlıklar → toplam 40 satır; DZ (41. ayrı iş) düşer; E (kullanıcı mesajı yok) atlanır.
Gerçek veri yok; kimlikler sabit (testte beklenen değerler).
"""
import json
import os
import sys
import time

ROOT = os.path.join(sys.argv[1], "projects")
NOW = time.time()


def gid(n: int) -> str:
    return f"00000000-0000-4000-8000-{n:012d}"


def write(proj: str, n: int, minutes: int, cwd: str, text: str | None, ai_title: str | None = None) -> None:
    d = os.path.join(ROOT, proj)
    os.makedirs(d, exist_ok=True)
    lines = []
    if ai_title:
        lines.append({"type": "ai-title", "title": ai_title})
    if text is not None:
        lines.append({"type": "user", "cwd": cwd, "uuid": f"u{n}", "timestamp": "2026-12-07T10:00:00Z",
                      "message": {"role": "user", "content": text}})
    lines.append({"type": "assistant", "cwd": cwd, "uuid": f"a{n}", "timestamp": "2026-12-07T10:00:01Z",
                  "message": {"role": "assistant", "content": [{"type": "text", "text": "Tamam."}]}})
    p = os.path.join(d, gid(n) + ".jsonl")
    with open(p, "w", encoding="utf-8", newline="\n") as f:
        f.write("".join(json.dumps(x, ensure_ascii=False) + "\n" for x in lines))
    t = NOW - minutes * 60
    os.utime(p, (t, t))


SORU, YAYIN = r"C:\Demo\Soru", r"C:\Demo\Yayin"
TALIMAT = "Talimat dosyasını oku ve uygula\nikinci satır başlığa girmez"
write("C--Demo-Soru", 1, 1, SORU, TALIMAT)                     # A1
write("C--Demo-Yayin", 2, 2, YAYIN, TALIMAT)                   # B1
write("C--Demo-Soru", 3, 3, SORU, "Başka iş")                  # AX
for k, n in enumerate(range(4, 9)):                            # A2..A6 (4..8 dk)
    write("C--Demo-Soru", n, 4 + k, SORU if n != 8 else "c:\\demo\\soru\\", TALIMAT)
write("C--Demo-Yayin", 9, 9, YAYIN, "Birinci istek", "Panel işi")   # P1
write("C--Demo-Yayin", 10, 10, YAYIN, "Bambaşka istek", "Panel işi")  # P2
write("C--Demo-Yayin", 11, 11, YAYIN, "Başlıkta <b>kalın</b> etiket")   # H
write("C--Demo-Yayin", 12, 12, YAYIN, None)                     # E: kullanıcı mesajı yok
for i in range(35):                                             # D01..D35 (20..54 dk)
    write("C--Demo-Diger", 100 + i, 20 + i, r"C:\Demo\Diger", f"Ayrı iş {i + 1:02d}")
write("C--Demo-Diger", 200, 65, r"C:\Demo\Diger", "Ayrı iş fazla")  # DZ: 41. ayrı satır, düşer
write("C--Demo-Soru", 201, 70, SORU, "Başka iş")                # AY: sınır doluyken AX'in eski kopyası
print("ortam hazır:", ROOT)
