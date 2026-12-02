"""Gemini hesap testi için Windows Kimlik Bilgisi Yöneticisi'nde sahte agy kimliği (yalnız test hedefleri, gerçek gemini:antigravity değil).

Kullanım: py -3.13 -I tools/sahte_agy_kimlik.py yaz <hedef> <email> | oku <hedef> | say <önek> | sil <önek>
"""
import ctypes
import ctypes.wintypes as w
import json
import sys


class CRED(ctypes.Structure):
    _fields_ = [("Flags", w.DWORD), ("Type", w.DWORD), ("TargetName", w.LPWSTR), ("Comment", w.LPWSTR),
                ("LastWritten", w.FILETIME), ("CredentialBlobSize", w.DWORD),
                ("CredentialBlob", ctypes.POINTER(ctypes.c_ubyte)), ("Persist", w.DWORD), ("AttributeCount", w.DWORD),
                ("Attributes", ctypes.c_void_p), ("TargetAlias", w.LPWSTR), ("UserName", w.LPWSTR)]


api = ctypes.windll.advapi32


def guvenli(hedef: str) -> str:
    if not hedef.startswith("claudepanel-test:"):
        sys.exit("yalnız claudepanel-test: hedefleri")
    return hedef


def yaz(hedef: str, email: str) -> None:
    blob = json.dumps({"token": {"access_token": "sahte"}, "auth_method": "consumer", "id_token_email": email}).encode()
    buf = (ctypes.c_ubyte * len(blob)).from_buffer_copy(blob)
    c = CRED(Type=1, TargetName=hedef, CredentialBlobSize=len(blob), CredentialBlob=buf, Persist=2, UserName="antigravity")
    if not api.CredWriteW(ctypes.byref(c), 0):
        sys.exit("yazılamadı")


def oku(hedef: str) -> str:
    p = ctypes.POINTER(CRED)()
    if not api.CredReadW(hedef, 1, 0, ctypes.byref(p)):
        return "yok"
    try:
        c = p.contents
        return json.loads(bytes(c.CredentialBlob[:c.CredentialBlobSize]))["id_token_email"]
    finally:
        api.CredFree(p)


def listele(onek: str) -> list[str]:
    n, p = w.DWORD(), ctypes.POINTER(ctypes.POINTER(CRED))()
    if not api.CredEnumerateW(onek + "*", 0, ctypes.byref(n), ctypes.byref(p)):
        return []
    try:
        return [p[i].contents.TargetName for i in range(n.value)]
    finally:
        api.CredFree(p)


komut, hedef = sys.argv[1], guvenli(sys.argv[2])
if komut == "yaz":
    yaz(hedef, sys.argv[3])
elif komut == "oku":
    print(oku(hedef))
elif komut == "say":
    print(len(listele(hedef)))
elif komut == "sil":
    for ad in listele(hedef):
        api.CredDeleteW(ad, 1, 0)
