// スマホ表示時のサイドメニュー開閉
document.addEventListener('click', function (e) {
  if (e.target.closest('[data-sidebar-open]')) {
    document.body.classList.add('sidebar-open');
  } else if (e.target.closest('[data-sidebar-close]')) {
    document.body.classList.remove('sidebar-open');
  }
});

// 確認ダイアログ付きのボタン・フォーム
document.addEventListener('submit', function (e) {
  var message = e.target.getAttribute('data-confirm');
  if (message && !window.confirm(message)) {
    e.preventDefault();
  }
});

// スタッフナビゲーターと同じ構成のマスタ画面（デモ）：タブ切替と、保存ボタンの案内
document.addEventListener('click', function (e) {
  var tab = e.target.closest('[data-sn-tab]');
  if (tab) {
    e.preventDefault();
    var win = tab.closest('[data-sn-tabs]');
    win.querySelectorAll('[data-sn-tab]').forEach(function (t) { t.classList.toggle('active', t === tab); });
    win.querySelectorAll('[data-sn-pane]').forEach(function (p) { p.classList.toggle('active', p.getAttribute('data-sn-pane') === tab.getAttribute('data-sn-tab')); });
    return;
  }
  var save = e.target.closest('[data-sn-save]');
  if (save) {
    e.preventDefault();
    var old = document.querySelector('.sn-toast');
    if (old) old.remove();
    var toast = document.createElement('div');
    toast.className = 'sn-toast';
    toast.textContent = '画面イメージのため、登録・更新はできません（項目と配置の確認用）。';
    document.body.appendChild(toast);
    setTimeout(function () { toast.remove(); }, 3000);
  }
});
