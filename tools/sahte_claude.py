# Testler için sahte claude: gerçek claude ÇALIŞMAZ, kota harcanmaz, ~/.claude'a yazılmaz.
# Panelin beklediği akışı taklit eder: stdin'den satır satır kullanıcı mesajı (stream-json) okur, stdout'a init + result yazar.
# Davranış mesaja göre:
#   "BEKLE" içeriyorsa      → yanıt vermez (oturum "çalışıyor" kalır)
#   commit istemi ise       → (PANEL-TAMAM işareti isteniyorsa) klasörde .sahte-karar varsa [PANEL-KARAR]; yoksa
#                             SAHTE_CLAUDE_GECIKME sn bekler, `git add -A && git commit` yapar, [PANEL-TAMAM] ile biter
#   kütük istemi ise        → (istemde GUNCELLEME_KUTUGU.md geçiyorsa) klasörde .sahte-karar varsa [PANEL-KARAR]; .sahte-bos
#                             varsa kütüğe dokunmadan [PANEL-TAMAM]; yoksa istemde sayılan dosyaların satırlarını kütükten
#                             çıkarır, sona KAPATILDI bölümü olarak yazar, [PANEL-TAMAM] ile biter
#   "ZAMANLA" içeriyorsa    → SAHTE_CLAUDE_KAYIT klasörüne bu oturumun konuşma kaydını yazar: iki CronCreate (biri tek seferlik),
#                             /loop komutu, dört ScheduleWakeup (son üçü noop: true), kullanım (token) bilgisi
#   planlı iş istemi ise   → (istem "[Planlı iş"/"[Planned task" ile başlıyorsa) PLAN-KARAR / PLAN-DOSYA / PLAN-CAKIS: bkz. plan()
#   durdurma istemi ise     → (istemde CronDelete geçiyorsa) kayda CronDelete + ScheduleWakeup stop yazar
#   "IZIN-ISTE" içeriyorsa  → stdout'a control_request/can_use_tool yazar (mcp__sahte__arac), stdin'deki control_response'u
#                             bekler; cevabı "IZIN-CEVAP\t<sid>\t<behavior>\t<message>" diye log'a yazar ve "izin: <behavior>" der
#   "IZIN-SESSIZ" içeriyorsa → control_request yazar, cevap gelmese de sonuna kadar bekler (zaman aşımı testi)
#   "MCP-CAGRI <json>"      → PANEL_MCP_TOKEN ile http://127.0.0.1:$CLAUDE_PANEL_PORT/mcp'ye JSON-RPC POST eder (panel MCP testi);
#                             "MCP-CAGRI-YANLIS" yanlış belirteçle. Cevap: "MCPCEVAP\t<sid>\t<http kodu>\t<gövde>" log'a
#   diğer                   → kısa yanıt
# Her açılış ve her mesaj SAHTE_CLAUDE_LOG dosyasına yazılır: "ACILIS\t<sid>\t<cwd>" / "HESAP\t<sid>\t<CLAUDE_CONFIG_DIR|->" /
# "MESAJ\t<sid>\t<cwd>\t<metin>".
# Çağıran .cmd argümanları iletmez (satır içi JSON'u cmd ayrıştıramıyor); bu betik argüman kullanmaz.
import json
import os
import subprocess
import sys
import time
import uuid
import urllib.request
import urllib.error

sys.stdin.reconfigure(encoding="utf-8")
sys.stdout.reconfigure(encoding="utf-8", newline="\n")
SID = str(uuid.uuid4())
CWD = os.getcwd()
LOG = os.environ.get("SAHTE_CLAUDE_LOG")
DELAY = float(os.environ.get("SAHTE_CLAUDE_GECIKME", "0"))
GIT = ["git", "-c", "user.name=Demo", "-c", "user.email=demo@example.invalid", "-c", "core.autocrlf=false", "-c", "commit.gpgsign=false"]


def log(*parts):
    if LOG:
        with open(LOG, "a", encoding="utf-8") as f:
            f.write("\t".join(parts) + "\n")


def out(obj):
    sys.stdout.write(json.dumps(obj, ensure_ascii=False) + "\n")
    sys.stdout.flush()


KAYIT = os.environ.get("SAHTE_CLAUDE_KAYIT")
_n = [0]


def kayit(tur, icerik, usage=None):
    """Konuşma kaydına (transkript) tek satır ekler; usage = (girdi, çıktı, önbelleğe yazılan)."""
    if not KAYIT:
        return
    os.makedirs(KAYIT, exist_ok=True)
    _n[0] += 1
    msg = {"role": tur, "content": icerik}
    if usage:
        msg.update(id=f"msg_{_n[0]}", model="claude-sahte-1",
                   usage={"input_tokens": usage[0], "output_tokens": usage[1], "cache_creation_input_tokens": usage[2], "cache_read_input_tokens": 9000})
    row = {"type": tur, "uuid": str(uuid.uuid4()), "timestamp": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()), "cwd": CWD, "message": msg}
    with open(os.path.join(KAYIT, SID + ".jsonl"), "a", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(row, ensure_ascii=False) + "\n")


def arac(ad, kimlik, girdi, usage):
    kayit("assistant", [{"type": "tool_use", "id": kimlik, "name": ad, "input": girdi}], usage)


def zamanla():
    kayit("user", "ZAMANLA")
    arac("CronCreate", "toolu_a", {"cron": "*/30 * * * *", "prompt": "Derleme durumunu denetle", "recurring": True}, (100, 50, 0))
    kayit("user", [{"type": "tool_result", "tool_use_id": "toolu_a", "content": "Scheduled recurring job a1b2c3d4"}])
    arac("CronCreate", "toolu_b", {"cron": "0 9 * * *", "prompt": "Sabah raporunu gönder", "recurring": False}, (200, 100, 1000))
    kayit("user", [{"type": "tool_result", "tool_use_id": "toolu_b", "content": "Scheduled one-shot job e5f6a7b8"}])
    kayit("user", "<command-message>loop</command-message>\n<command-name>/loop</command-name>\n<command-args>5m dağıtım durumunu denetle</command-args>")
    for i in range(4):
        arac("ScheduleWakeup", f"toolu_w{i}", {"delaySeconds": 300, "reason": "Dağıtım sürüyor mu diye bakılacak", "prompt": "/loop 5m dağıtım durumunu denetle", "noop": i > 0}, (10, 20, 0))


def durdur():
    arac("CronDelete", "toolu_d1", {"id": "a1b2c3d4"}, (5, 5, 0))
    arac("CronDelete", "toolu_d2", {"id": "e5f6a7b8"}, (5, 5, 0))
    arac("ScheduleWakeup", "toolu_ws", {"stop": True, "reason": "durduruldu"}, (5, 5, 0))


def plan(text):
    """Planlı iş istemi (PlanRunner): PLAN-KARAR → karar işareti; PLAN-DOSYA → plan.txt yazar ve commit eder;
    PLAN-CAKIS → ortak.txt'yi değiştirip commit eder (ana dalla çakışma testi); diğer → değişiklik yapmadan biter."""
    if "PLAN-KARAR" in text:
        return "[KARAR-BEKLIYOR]\nHangi sürüm kullanılsın? A ya da B."
    target = "ortak.txt" if "PLAN-CAKIS" in text else "plan.txt" if "PLAN-DOSYA" in text else None
    if not target:
        return "[GECE-BITTI]\nYapılacak bir şey yoktu."
    time.sleep(DELAY)
    with open(os.path.join(CWD, target), "w", encoding="utf-8", newline="\n") as f:
        f.write("planlı işin yazdığı satır\n")
    a = subprocess.run(GIT + ["add", "-A"], cwd=CWD, capture_output=True, text=True)
    c = subprocess.run(GIT + ["commit", "-q", "-m", "Planlı iş: " + target], cwd=CWD, capture_output=True, text=True)
    if a.returncode or c.returncode:  # testte "nochange" çıkarsa nedeni log'da görünsün
        log("GIT", SID, str(a.returncode), str(c.returncode), " ".join((a.stderr + c.stderr + c.stdout).split())[:400])
    return f"[GECE-BITTI]\n- {target} yazıldı ve commit edildi"


log("ACILIS", SID, CWD)
# Hangi Claude hesabıyla açıldı (hesap_test.sh: öteki hesapta devam)
log("HESAP", SID, os.environ.get("CLAUDE_CONFIG_DIR") or "-")
log("MCPENV", SID, "var" if os.environ.get("PANEL_MCP_TOKEN") else "yok")
izin_bekleyen = {}


def mcp_cagri(govde, belirtec):
    url = f"http://127.0.0.1:{os.environ.get('CLAUDE_PANEL_PORT', '8790')}/mcp"
    req = urllib.request.Request(url, data=govde.encode("utf-8"), method="POST",
                                 headers={"Content-Type": "application/json", "Authorization": "Bearer " + belirtec})
    try:
        with urllib.request.urlopen(req, timeout=10) as r:
            return r.status, r.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode("utf-8")
first = True
bekleyen = None
for line in sys.stdin:
    try:
        msg = json.loads(line)
    except json.JSONDecodeError:
        continue
    if msg.get("type") == "control_request" and msg.get("request", {}).get("subtype") == "interrupt":
        # Bekleyen işi durdur (kota_devam_test.sh: durdurulan iş sınır metniyle bitse de kota durması sayılmamalı)
        if bekleyen is not None:
            hata = "You've hit your limit · resets 5pm" if "KOTA-DOLDU" in bekleyen else "Request interrupted by user"
            out({"type": "result", "subtype": "error_during_execution", "is_error": True, "result": hata,
                 "session_id": SID, "total_cost_usd": 0})
            bekleyen = None
        continue
    if msg.get("type") == "control_request" and msg.get("request", {}).get("subtype") == "set_model":
        # Yazışma alanında /model (izin_test.sh): modeli log'a yaz, gerçek claude gibi başarı cevabı ver
        log("MODEL", SID, str(msg["request"].get("model")))
        out({"type": "control_response", "response": {"subtype": "success", "request_id": msg.get("request_id"),
                                                       "response": {"model": str(msg["request"].get("model"))}}})
        continue
    if msg.get("type") == "control_request" and msg.get("request", {}).get("subtype") in ("set_permission_mode", "apply_flag_settings"):
        # Araç satırı (0.48.0): izin modu ve çaba; log'a "AYAR\t<sid>\t<altür>\t<değer>"
        rq = msg["request"]
        deger = rq.get("mode") if rq["subtype"] == "set_permission_mode" else json.dumps(rq.get("settings"), ensure_ascii=False)
        log("AYAR", SID, rq["subtype"], str(deger))
        out({"type": "control_response", "response": {"subtype": "success", "request_id": msg.get("request_id")}})
        continue
    if msg.get("type") == "control_response":
        yanit = msg.get("response", {}).get("response", {})
        rid = msg.get("response", {}).get("request_id")
        if rid in izin_bekleyen:
            izin_bekleyen.pop(rid)
            log("IZIN-CEVAP", SID, str(yanit.get("behavior")), str(yanit.get("message", "")), json.dumps(yanit.get("updatedPermissions", ""), ensure_ascii=False))
            out({"type": "result", "subtype": "success", "is_error": False, "result": "izin: " + str(yanit.get("behavior")),
                 "session_id": SID, "total_cost_usd": 0})
        continue
    if msg.get("type") != "user":
        continue
    text = msg.get("message", {}).get("content", "")
    log("MESAJ", SID, CWD, text.replace("\n", " ")[:1200])
    if first:
        out({"type": "system", "subtype": "init", "session_id": SID, "model": "claude-sahte-1", "slash_commands": [],
             "mcp_servers": [{"name": "panel", "status": "connected"}, {"name": "cloudflare", "status": "needs-auth"},
                             {"name": "bozuk", "status": "failed"},
                             {"name": "claude.ai Gmail", "status": "needs-auth"}, {"name": "claude.ai Notion", "status": "needs-auth"}]})
        first = False
    if "IZIN-ISTE" in text or "IZIN-SESSIZ" in text:
        rid = "req-" + str(uuid.uuid4())[:8]
        izin_bekleyen[rid] = True
        out({"type": "control_request", "request_id": rid, "request": {
            "subtype": "can_use_tool", "tool_name": "mcp__sahte__arac", "mcp_server": {"name": "sahte", "source": "user"},
            "display_name": "Sahte araç", "input": {"komut": "ls", "parola": "PAROLA-LOGLANMAMALI"},
            "permission_suggestions": [{"type": "addRules", "rules": [{"toolName": "mcp__sahte__arac"}], "behavior": "allow",
                                        "destination": "localSettings"}],
            "tool_use_id": "toolu_" + rid}})
        continue
    if text.startswith("MCP-CAGRI"):
        belirtec = "yanlis-belirtec" if text.startswith("MCP-CAGRI-YANLIS") else os.environ.get("PANEL_MCP_TOKEN", "")
        kod, govde = mcp_cagri(text.split(" ", 1)[1] if " " in text else "{}", belirtec)
        log("MCPCEVAP", SID, str(kod), govde.replace("\n", " ")[:3000])
        out({"type": "result", "subtype": "success", "is_error": False, "result": "mcp " + str(kod), "session_id": SID, "total_cost_usd": 0})
        continue
    if "BEKLE" in text:
        bekleyen = text
        continue
    if text.startswith(("[Planlı iş", "[Planned task")):
        reply = plan(text)
    elif "[PANEL-TAMAM]" in text and "GUNCELLEME_KUTUGU.md" in text:
        ledger = os.path.join(CWD, "GUNCELLEME_KUTUGU.md")
        if os.path.exists(os.path.join(CWD, ".sahte-karar")):
            reply = "Hangi bölümün kapatılacağı belirsiz.\n[PANEL-KARAR]"
        elif os.path.exists(os.path.join(CWD, ".sahte-bos")):
            reply = "Kütük güncellendi.\n[PANEL-TAMAM]"
        else:
            time.sleep(DELAY)
            names = [os.path.basename(row[2:].strip().replace("\\", "/")) for row in text.split("\n") if row.startswith("- ")]
            with open(ledger, encoding="utf-8") as f:
                rows = f.read().split("\n")
            closed = [r for r in rows if any(n and n in r for n in names)]
            rows = [r for r in rows if r not in closed]
            with open(ledger, "w", encoding="utf-8", newline="\n") as f:
                f.write("\n".join(rows).rstrip("\n") + "\n\n## KAPATILDI — DRIVE'A YÜKLENDİ (sahte oturum)\n\n" + "\n".join(closed) + "\n")
            reply = "Kütük güncellendi.\n[PANEL-TAMAM]"
    elif "[PANEL-TAMAM]" in text:
        if os.path.exists(os.path.join(CWD, ".sahte-karar")):
            reply = "Bu dosyada parola olabilir, commit etmedim.\n[PANEL-KARAR]"
        else:
            time.sleep(DELAY)
            subprocess.run(GIT + ["add", "-A"], cwd=CWD, capture_output=True)
            birak = os.path.join(CWD, ".sahte-birak")  # gerçek claude gibi bazı dosyaları atlayıp yine "tamam" der
            if os.path.exists(birak):
                with open(birak, encoding="utf-8") as f:
                    for ad in filter(None, (s.strip() for s in f)):
                        subprocess.run(GIT + ["reset", "-q", "--", ad], cwd=CWD, capture_output=True)
            r = subprocess.run(GIT + ["commit", "-q", "-m", "Sahte commit"], cwd=CWD, capture_output=True)
            reply = "Değişiklikler commit edildi.\n[PANEL-TAMAM]" if r.returncode == 0 else "Commit yapılamadı.\n[PANEL-KARAR]"
    elif "KOTA-DOLDU" in text:  # kota_devam_test.sh: claude CLI'nin sınır hatası
        out({"type": "result", "subtype": "success", "is_error": True, "result": "You've hit your limit · resets 5pm",
             "session_id": SID, "total_cost_usd": 0})
        continue
    elif "UZUN-RATE" in text:  # kota_devam_test.sh: konu olarak "rate limit" geçen uzun normal yanıt
        reply = "API istemcisine rate limit reached durumunda yeniden deneme ekledim. " + "Ayrıntı. " * 60
    elif "ZAMANLA" in text:
        zamanla()
        reply = "zamanlandı"
    elif "CronDelete" in text:
        durdur()
        reply = "Tekrarlı işler durduruldu."
    else:
        reply = "tamam"
    out({"type": "result", "subtype": "success", "is_error": False, "result": reply, "session_id": SID, "total_cost_usd": 0})
