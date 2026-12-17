// 0.42.0 düzeni (sol menü, durum süzgeci, "Senden bir şey bekleyenler", toplu hesap değiştirme) metinleri.
// i18n.js'ten sonra yüklenir, aynı sözlüğe eklenir.
(() => {
  "use strict";
  Object.assign(window.I18N.tr, {
    railToggle: "Menüyü daralt / aç (Ctrl B)", aiHelpers: "Yardımcı yapay zekâ", aiFull: "dolu", aiOpensAt: "açılış {0}",
    fAll: "Tümü", fPerm: "Yetki", fAsk: "Soru", fIdle: "Bekliyor", fBusy: "Çalışıyor", fNone: "Bu süzgeçte oturum yok",
    focusTitle: "Senden bir şey bekleyenler", focusPermN: "{0} yetki", focusAskN: "{0} soru",
    agPermN: "{0} yetki", agAskN: "{0} soru", agAllFocus: "Bu hesabın oturumları yukarıda, Senden bir şey bekleyenler bölümünde", qFive: "5 saat", qWeek: "Hafta",
    bulkSelect: "Seç", bulkSwitchTo: "{0} hesabına geçir", bulkSwitchTitle: "{0} oturum {1} hesabına geçsin mi?",
    bulkSwitchText: "Oturumlar kapatılıp aynı konuşmayla {0} hesabında açılır; konuşmalar kaybolmaz. Çalışan oturumlar atlanır, işi bitince yeniden seçin.",
    bulkSkippedAcct: "{0} oturum atlandı (çalışıyor ya da zaten o hesapta)"
  });
  Object.assign(window.I18N.en, {
    railToggle: "Collapse / expand menu (Ctrl B)", aiHelpers: "Helper AI", aiFull: "full", aiOpensAt: "opens {0}",
    fAll: "All", fPerm: "Permission", fAsk: "Question", fIdle: "Waiting", fBusy: "Working", fNone: "No sessions match this filter",
    focusTitle: "Waiting on you", focusPermN: "{0} permission", focusAskN: "{0} question",
    agPermN: "{0} permission", agAskN: "{0} question", agAllFocus: "This account's sessions are above, under Waiting on you", qFive: "5 hours", qWeek: "Week",
    bulkSelect: "Select", bulkSwitchTo: "Move to {0}", bulkSwitchTitle: "Move {0} sessions to {1}?",
    bulkSwitchText: "The sessions are closed and reopened with the same conversation on {0}; nothing is lost. Working sessions are skipped; select them again when they finish.",
    bulkSkippedAcct: "{0} sessions skipped (working or already on that account)"
  });
})();
