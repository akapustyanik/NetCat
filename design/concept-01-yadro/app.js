/* ============================================================
   NetCat — концепт «ЯДРО» — интерактивный прототип.
   Вся «логика» — правдоподобная имитация состояний для демо:
   вкладки, машина состояний ядра, оверлеи-диалоги, тумблеры,
   тесты, журнал, симуляция трея. Реального VPN нет.
   Страница остаётся осмысленной и без JS: вкладки и диалоги —
   статичный разметка, JS лишь оживляет их.
   ============================================================ */
(function () {
  'use strict';

  var $ = function (sel) { return document.querySelector(sel); };
  var $$ = function (sel) { return Array.prototype.slice.call(document.querySelectorAll(sel)); };

  var body = document.body;
  var win = $('#appWindow');
  var reduceMotion = window.matchMedia &&
    window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  /* ---------- Статус-бар и журнал ---------- */

  var line1 = $('#statusLine1');
  var line2 = $('#statusLine2');
  var logBox = $('#journalLog');

  function setStatus(text) { line1.textContent = text; }

  function setTestStatus(text) { line2.textContent = text; }

  function nowStamp() {
    var d = new Date();
    var p = function (n, w) { return String(n).padStart(w || 2, '0'); };
    return p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds()) +
      '.' + p(d.getMilliseconds(), 3);
  }

  function log(msg) {
    if (!logBox) return;
    var row = document.createElement('div');
    var t = document.createElement('span');
    t.className = 'log-time';
    t.textContent = nowStamp();
    row.appendChild(t);
    row.appendChild(document.createTextNode('  ' + msg));
    logBox.insertBefore(row, logBox.firstChild);
    while (logBox.children.length > 300) logBox.removeChild(logBox.lastChild);
  }

  /* ---------- Машина состояний ядра ---------- */

  var VpnStatus = {
    idle: 'VPN отключён',
    connecting: 'VPN подключается · TUN запускается…',
    connected: 'VPN подключён',
    error: 'VPN запущен · тест трафика не пройден',
    offline: 'Физическая сеть недоступна · ожидание подключения…'
  };

  var HealthDetails = {
    idle: 'Подключите VPN для проверки доступа.',
    connecting: 'Проверяю профиль и системный маршрут. Это займёт несколько секунд.',
    connected: 'Профиль: Доступен · 28 мс',
    error: 'Профиль: ошибка защищённого соединения (TLS). Попробовать другой профиль?',
    offline: 'Ожидают восстановления: VPN. Физический интерфейс изменился.'
  };

  var CoreLabel = {
    idle: 'Подключить VPN',
    connecting: 'Отмена',
    connected: 'Отключить VPN',
    error: 'Повторить подключение',
    offline: 'Ожидание сети…'
  };

  var CoreClass = {
    idle: 'core--idle',
    connecting: 'core--connecting',
    connected: 'core--connected',
    error: 'core--error',
    offline: 'core--offline'
  };

  var StatusClass = {
    idle: 'status--muted',
    connecting: 'status--warn',
    connected: 'status--ok',
    error: 'status--danger',
    offline: 'status--muted'
  };

  var POWER_SVG =
    '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" ' +
    'stroke-linecap="round" aria-hidden="true"><path d="M12 3v8"/>' +
    '<path d="M6.3 6.6a8 8 0 1 0 11.4 0"/></svg>';

  var SHIELD_SVG =
    '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" ' +
    'stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' +
    '<path d="M12 3l7 2.9v5.2c0 4.4-2.9 7.4-7 8.9-4.1-1.5-7-4.5-7-8.9V5.9L12 3z"/>' +
    '<path d="M9 12.1l2.1 2.1 4-4.2"/></svg>';

  var state = 'connected';
  var connectTimer = null;
  var testBusy = false;

  var coreBtn = $('#coreBtn');
  var coreGlyph = $('#coreGlyph');
  var coreLabel = $('#coreLabel');
  var vpnStatus = $('#vpnStatus');
  var healthDetails = $('#healthDetails');
  var btnCancelOp = $('#btnCancelOp');
  var btnStopTest = $('#btnStopTest');

  var CoreAria = {
    idle: 'VPN отключён. Нажмите, чтобы подключить.',
    connecting: 'Подключение. Нажмите, чтобы отменить.',
    connected: 'VPN подключён: Финляндия, 28 миллисекунд. Нажмите, чтобы отключить.',
    error: 'Ошибка: сервер не отвечает. Нажмите, чтобы повторить подключение.',
    offline: 'Физическая сеть недоступна, ожидание подключения…'
  };

  var lastRendered = null;   /* состояние предыдущего кадра — для угасания ауры */

  function renderState() {
    body.dataset.state = state;
    coreBtn.className = 'core core--home ' + CoreClass[state];
    coreBtn.setAttribute('aria-label', CoreAria[state]);
    vpnStatus.className = 'vpn-status ' + StatusClass[state];
    vpnStatus.textContent = VpnStatus[state];
    healthDetails.textContent = HealthDetails[state];
    coreLabel.textContent = CoreLabel[state];
    btnCancelOp.disabled = state !== 'connecting';

    if (state === 'connected') coreGlyph.innerHTML = SHIELD_SVG;
    else if (state === 'idle' || state === 'offline') coreGlyph.innerHTML = POWER_SVG;
    else if (state === 'error') coreGlyph.textContent = '!';
    else coreGlyph.textContent = '2 с';

    var connected = state === 'connected';
    $('#spdDown').textContent = connected ? '12,41 Мбит/с' : '— Мбит/с';
    $('#spdUp').textContent = connected ? '3,10 Мбит/с' : '— Мбит/с';
    $('#spdPing').textContent = connected ? '28 мс' : '— мс';

    /* ФИКС 3: уход из подключённого состояния — аура сначала гаснет
       (~1,3 с), потом проявляется тон нового состояния. */
    if (lastRendered === 'connected' && state !== 'connected') dimAura();
    lastRendered = state;
  }

  /* Угасание ауры при выключении VPN */
  var auraLayer = document.querySelector('.aura-layer');
  var auraDimTimer = null;

  function dimAura() {
    if (!auraLayer) return;
    if (auraDimTimer) { clearTimeout(auraDimTimer); auraDimTimer = null; }
    auraLayer.classList.remove('aura-dim');
    if (reduceMotion) return;   /* аура статична: смена тона мгновенна */
    /* двойной rAF: гарантируем, что текущий тон применился до анимации */
    requestAnimationFrame(function () {
      requestAnimationFrame(function () {
        auraLayer.classList.add('aura-dim');
        auraDimTimer = setTimeout(function () {
          auraDimTimer = null;
          auraLayer.classList.remove('aura-dim');
        }, 1300);
      });
    });
  }

  function setState(next, note) {
    if (connectTimer) { clearTimeout(connectTimer); connectTimer = null; }
    state = next;
    renderState();
    if (note) { setStatus(note); }
    log(VpnStatus[next]);
  }

  function connect() {
    state = 'connecting';
    renderState();
    setStatus('Подключение…');
    log('VPN подключается · TUN запускается…');
    connectTimer = setTimeout(function () {
      connectTimer = null;
      state = 'connected';
      renderState();
      setStatus('Готово');
      log('VPN подключён');
    }, 2000);
  }

  function disconnect() {
    state = 'connecting';   /* короткая фаза отмены, затем выключено */
    renderState();
    setStatus('Отключение…');
    connectTimer = setTimeout(function () {
      connectTimer = null;
      state = 'idle';
      renderState();
      setStatus('Готово');
      log('VPN отключён');
    }, reduceMotion ? 200 : 800);
  }

  coreBtn.addEventListener('click', function () {
    if (state === 'connected') disconnect();
    else if (state === 'connecting') {
      if (connectTimer) { clearTimeout(connectTimer); connectTimer = null; }
      state = 'idle';
      renderState();
      setStatus('Операция отменена');
      log('Операция отменена');
    }
    else connect();
  });

  btnCancelOp.addEventListener('click', function () {
    if (connectTimer) { clearTimeout(connectTimer); connectTimer = null; }
    state = 'idle';
    renderState();
    setStatus('Операция отменена');
    log('Операция отменена');
  });

  /* Живые метрики: только при подключено, кросс-фейд значений */
  setInterval(function () {
    if (state !== 'connected') return;
    var d = $('#spdDown'), u = $('#spdUp'), p = $('#spdPing');
    d.style.opacity = '0'; u.style.opacity = '0'; p.style.opacity = '0';
    setTimeout(function () {
      d.textContent = (11.8 + Math.random() * 1.4).toFixed(2).replace('.', ',') + ' Мбит/с';
      u.textContent = (2.7 + Math.random() * 0.8).toFixed(2).replace('.', ',') + ' Мбит/с';
      p.textContent = Math.round(26 + Math.random() * 5) + ' мс';
      d.style.opacity = '1'; u.style.opacity = '1'; p.style.opacity = '1';
    }, 120);
  }, 2600);

  /* ---------- Тесты и отмена теста ----------
     statusText повторяет vocabulary TestStatus программы:
     «Тест: {имя}», «Передача данных: {имя}», «Zapret: {стратегия}». */

  function startTest(statusText, logLabel) {
    if (testBusy) return;
    testBusy = true;
    btnStopTest.disabled = false;
    var abort = $('#btnAbortTest');
    if (abort) abort.disabled = false;
    setTestStatus(statusText);
    setStatus('Готово');
    log((logLabel || statusText) + ': проверяю…');
    setTimeout(function () {
      if (!testBusy) return;
      testBusy = false;
      btnStopTest.disabled = true;
      if (abort) abort.disabled = true;
      setTestStatus('Проверка завершена');
      log((logLabel || statusText) + ': доступен, 28 мс');
    }, 1600);
  }

  function selectedProfileName() {
    var sel = $('#profileSelect');
    if (!sel) return 'профиль';
    return sel.options[sel.selectedIndex].text.split(' · ').slice(0, 2).join(' · ');
  }

  function cancelTest() {
    if (!testBusy) return;
    testBusy = false;
    btnStopTest.disabled = true;
    var abort = $('#btnAbortTest');
    if (abort) abort.disabled = true;
    setTestStatus('Проверка отменена');
    log('Проверка отменена');
  }

  btnStopTest.addEventListener('click', cancelTest);
  $('#btnAbortTest').addEventListener('click', cancelTest);

  /* ---------- Вкладки ---------- */

  var tabBtns = $$('.tab-btn');

  function activateTab(name, focus) {
    selwClose();
    tabBtns.forEach(function (b) {
      var on = b.dataset.tab === name;
      b.setAttribute('aria-selected', on ? 'true' : 'false');
      b.tabIndex = on ? 0 : -1;
      var panel = $('#panel-' + b.dataset.tab);
      if (panel) {
        panel.classList.toggle('is-active', on);
        panel.hidden = !on;
      }
      if (on && focus) b.focus();
    });
  }

  tabBtns.forEach(function (b) {
    b.addEventListener('click', function () { activateTab(b.dataset.tab); });
  });

  $('#tablist').addEventListener('keydown', function (e) {
    var idx = tabBtns.findIndex(function (b) { return b.getAttribute('aria-selected') === 'true'; });
    var next = null;
    if (e.key === 'ArrowRight') next = (idx + 1) % tabBtns.length;
    else if (e.key === 'ArrowLeft') next = (idx - 1 + tabBtns.length) % tabBtns.length;
    else if (e.key === 'Home') next = 0;
    else if (e.key === 'End') next = tabBtns.length - 1;
    if (next === null) return;
    e.preventDefault();
    activateTab(tabBtns[next].dataset.tab, true);
  });

  $$('[data-tab-goto]').forEach(function (b) {
    b.addEventListener('click', function () { activateTab(b.dataset.tabGoto); });
  });

  /* ---------- Диалоги-оверлеи ---------- */

  var overlayRoot = $('#overlayRoot');
  var overlayDim = $('#overlayDim');
  var lastFocus = null;
  var dlgStack = [];   /* стек открытых диалогов: Esc закрывает верхний */

  function openDialog(id) {
    closeTrayMenu();
    var dlg = $('#' + id);
    if (!dlg) return;
    if (overlayRoot.hidden) lastFocus = document.activeElement;
    overlayRoot.hidden = false;
    if (dlgStack.indexOf(id) === -1) dlgStack.push(id);
    dlg.hidden = false;
    var f = dlg.querySelector('button, input, select, textarea, [tabindex]');
    if (f) f.focus();
  }

  function closeDialog() {
    if (!dlgStack.length) return false;
    selwClose();
    var id = dlgStack.pop();
    var dlg = $('#' + id);
    if (dlg) dlg.hidden = true;
    if (!dlgStack.length) {
      overlayRoot.hidden = true;
      if (lastFocus && lastFocus.focus) lastFocus.focus();
      lastFocus = null;
    }
    return true;
  }

  $$('[data-open]').forEach(function (b) {
    b.addEventListener('click', function () { openDialog(b.dataset.open); });
  });

  overlayRoot.addEventListener('click', function (e) {
    if (e.target === overlayDim || e.target.closest('[data-close]')) closeDialog();
  });

  /* ---------- Confirm (MessageBox-подобный оверлей) ---------- */

  var CONFIRMS = {
    'cleanup': ['Очистка ресурсов NetCat',
      'Работают: VPN, Zapret.\n\nДа — остановить перечисленные компоненты и очистить их ресурсы. VPN временно отключится; после проверки ресурсов будет предпринята попытка восстановления. Telegram, если он был подключён, потребуется включить снова.\nНет — очистить только неиспользуемые ресурсы.'],
    'sub-delete': ['Удаление подписки',
      'Удалить подписку «Моя подписка» и её профили (3)?\n\nДругие подписки и локальные профили сохранятся.'],
    'rule-delete': ['Удаление правила',
      'Удалить выбранное правило маршрутизации? Остальные правила и встроенные маршруты сохранятся.'],
    'exe': ['Добавить EXE',
      'Откроется файловый выбор «Приложения|*.exe» с мультивыбором. Добавленные пути станут правилами «Путь к приложению».'],
    'trust': ['Доверие издателю NetCat',
      'Добавить сертификат NetCat в доверенные текущего пользователя Windows?\n\nSHA256: 3FA2 9C11 D470 856E 0B9D 44F7 AA13 5C28 61E0 90DB 7745 F302 8E6C D154 72AB'],
    'untrust': ['Удалить доверие',
      'Удалить доверие к сертификату NetCat для текущего пользователя Windows? Автоустановка будет выключена.']
  };

  function confirmBox(key, onYes) {
    var c = CONFIRMS[key];
    if (!c) return;
    $('#dlg-confirm-title').textContent = c[0];
    var t = $('#dlgConfirmText');
    t.innerHTML = '';
    c[1].split('\n').forEach(function (line, i, arr) {
      t.appendChild(document.createTextNode(line));
      if (i < arr.length - 1) t.appendChild(document.createElement('br'));
    });
    openDialog('dlg-confirm');
    var yes = $('#dlg-confirm').querySelectorAll('.dialog-foot .btn')[2];
    yes.onclick = function () { closeDialog(); if (onYes) onYes(); };
  }

  $$('[data-confirm]').forEach(function (b) {
    b.addEventListener('click', function () {
      var key = b.dataset.confirm;
      if (key === 'cleanup') {
        confirmBox(key, function () {
          log('Очистка ресурсов: результат — успешно.');
          setStatus('Готово');
        });
      } else if (key === 'sub-delete') {
        confirmBox(key, function () { log('Подписка «Моя подписка» удалена.'); setStatus('Готово'); });
      } else if (key === 'rule-delete') {
        confirmBox(key, function () { log('Правило удалено. Применяю маршрутизацию…'); setStatus('Готово'); });
      } else if (key === 'exe') {
        confirmBox(key, function () { log('Правила «Путь к приложению» добавлены.'); setStatus('Готово'); });
      } else if (key === 'trust') {
        confirmBox(key, function () {
          $('#publisherTrust').textContent = 'Сертификат NetCat добавлен для текущего пользователя Windows.';
          $('#btnRemoveTrust').disabled = false;
          log('Доверие издателю NetCat добавлено.');
          setStatus('Готово');
        });
      } else if (key === 'untrust') {
        confirmBox(key, function () {
          $('#publisherTrust').textContent = 'Сертификат NetCat ещё не добавлен в доверенные.';
          $('#btnRemoveTrust').disabled = true;
          log('Доверие к сертификату NetCat удалено.');
          setStatus('Готово');
        });
      }
    });
  });

  $('#btnTrustCert').addEventListener('click', function () { confirmBox('trust'); });
  $('#btnRemoveTrust').addEventListener('click', function () { confirmBox('untrust'); });

  /* ---------- Тумблеры и модули ---------- */

  var modules = { zapret: true, telegram: true, openvpn: false, tor: false, vpn: true };

  function syncModuleUI() {
    $$('[data-module]').forEach(function (sw) {
      var on = !!modules[sw.dataset.module];
      sw.classList.toggle('is-on', on);
      sw.setAttribute('aria-checked', on ? 'true' : 'false');
    });
    $('#zapretStatus').textContent = modules.zapret
      ? 'Запущен: tls13-split · валидация пройдена' : 'Zapret остановлен';
    $('#zapretTabStatus').textContent = $('#zapretStatus').textContent;
    $('#telegramStatus').textContent = modules.telegram
      ? 'Работает · 127.0.0.1:1443' : 'WS proxy выключен';
    $('#telegramModulesStatus').textContent = $('#telegramStatus').textContent;
    $('#openvpnStatus').textContent = modules.openvpn
      ? 'OpenVPN подключён' : 'OpenVPN отключён';
    $('#torStatus').textContent = modules.tor
      ? 'Tor активен · самостоятельная маршрутизация' : 'Tor выключен';
    $('#torMode').textContent = modules.tor
      ? 'Самостоятельная маршрутизация · TCP через Tor' : 'Tor не используется';
    $('#torExit').textContent = modules.tor ? 'Tor Exit IP: 185.220.101.7' : 'Tor Exit IP: Не определён';
    $('#torCountry').textContent = modules.tor ? 'Страна: Германия' : 'Страна: Не определена';
    $('#torSettingsStatus').textContent = modules.tor ? 'Готов · HTTPS подтверждён' : 'Выключен';
    $('#torBootstrap').textContent = modules.tor ? 'Bootstrap: 100%' : 'Bootstrap: 0%';
    $('#torProgress').style.width = modules.tor ? '100%' : '0%';
    $('#torProcessDetails').textContent = modules.tor
      ? 'Tor 15.0.5 · процесс 8124 · принято 148 МБ · отправлено 22 МБ'
      : 'Tor 15.0.5 · процесс остановлен';
    var startTor = $('#btnStartTor'), stopTor = $('#btnStopTor'), restartTor = $('#btnRestartTor');
    startTor.disabled = modules.tor;
    stopTor.disabled = !modules.tor;
    restartTor.disabled = !modules.tor;
    syncTrayChecks();
  }

  function toggleModule(name) {
    modules[name] = !modules[name];
    syncModuleUI();
    var names = { zapret: 'Zapret', telegram: 'Telegram · WS proxy', openvpn: 'OpenVPN', tor: 'Tor', vpn: 'VPN' };
    log(names[name] + ': ' + (modules[name] ? 'включено' : 'выключено'));
  }

  document.addEventListener('click', function (e) {
    var sw = e.target.closest('.switch');
    if (sw && !sw.id) {
      if (sw.dataset.module) toggleModule(sw.dataset.module);
      else {
        var on = sw.classList.toggle('is-on');
        sw.setAttribute('aria-checked', on ? 'true' : 'false');
      }
      return;
    }
    if (sw && sw.id) {
      var on2 = sw.classList.toggle('is-on');
      sw.setAttribute('aria-checked', on2 ? 'true' : 'false');
      if (sw.id === 'autostartSwitch') {
        $('#autostartStatus').textContent = on2 ? 'Автозапуск включён' : 'Автозапуск выключен';
      }
      if (sw.id === 'tunSwitch') {
        setStatus(on2
          ? 'TUN включён. Для всего компьютера.'
          : 'TUN выключен. Приложения настраиваются на локальный прокси вручную.');
      }
    }
  });

  /* ---------- Прочие действия ---------- */

  $$('[data-test]').forEach(function (b) {
    b.addEventListener('click', function () {
      var kind = b.dataset.test;               /* Тест/Трафик · выбранного/всех */
      var isTraffic = kind.indexOf('Трафик') === 0;
      var target = kind.indexOf('выбранного') !== -1 ? selectedProfileName() : 'все профили';
      startTest(
        (isTraffic ? 'Передача данных: ' : 'Тест: ') + target,
        (isTraffic ? 'Передача данных · ' : 'HTTP-тест · ') + target
      );
    });
  });

  $$('[data-zap]').forEach(function (b) {
    b.addEventListener('click', function () {
      var action = b.dataset.zap;
      if (action === 'Остановить') {
        modules.zapret = false; syncModuleUI();
        setStatus('Zapret остановлен'); log('Zapret остановлен');
      } else if (action === 'Запустить выбранную') {
        modules.zapret = true; syncModuleUI();
        setStatus('Запущен: tls13-split'); log('Запущен: tls13-split');
      } else if (action === 'Тест выбранной') {
        startTest('Zapret: tls13-split', 'HTTP-тест · tls13-split');
      } else if (action === 'Автовыбор') {
        startTest('Zapret: автовыбор стратегий', 'Автовыбор');
      } else if (action === 'Полная проверка всех стратегий') {
        startTest('Zapret: полная проверка', 'Полная проверка всех стратегий');
      } else {
        setStatus('Готово'); log(action + ': выполнено');
      }
    });
  });

  $$('[data-journal]').forEach(function (b) {
    b.addEventListener('click', function () {
      log(b.dataset.journal);
      setStatus(b.dataset.journal);
    });
  });

  $$('[data-set-state]').forEach(function (b) {
    b.addEventListener('click', function () { setState(b.dataset.setState, 'Готово'); });
  });

  $('#profileSelect').addEventListener('change', function (e) {
    setStatus('Профиль выбран');
    log('Профиль выбран: ' + e.target.value);
  });

  $('#modeSelect').addEventListener('change', function (e) {
    setStatus('Режим: ' + e.target.value);
    log('Режим маршрутизации: ' + e.target.value);
  });

  $('#commonMode').addEventListener('change', function (e) {
    setStatus('Режим: ' + e.target.value);
    log('Общий режим: ' + e.target.value);
  });

  $('#btnApplyRules').addEventListener('click', function () {
    setStatus('Правила применены'); log('Правила применены');
  });

  $('#btnApplyScenario').addEventListener('click', function () {
    setStatus('Правила применены'); log('Сценарий применён');
  });

  $('#btnPreset').addEventListener('click', function () {
    log('Добавлено правил: 2. Реклама блокируется; RU-сайты идут напрямую. Ваши прежние правила выше в списке.');
    setStatus('Готово');
  });

  $('#btnCheckUpdates').addEventListener('click', function () {
    $('#updateStatus').textContent = 'Проверяю обновления компонентов…';
    setTimeout(function () {
      $('#updateStatus').textContent = 'Выберите доступные обновления.';
      log('Проверка обновлений завершена');
    }, 1500);
  });

  $('#btnUpdateSelected').addEventListener('click', function () {
    $('#updateStatus').textContent = 'Скачиваю и проверяю NetCat через VPN…';
    setTimeout(function () { $('#updateStatus').textContent = 'Устанавливаю sing-box…'; }, 900);
    setTimeout(function () {
      $('#updateStatus').textContent = 'Установлено компонентов: 1.';
      $('#updateBanner').hidden = true;
      log('Обновление установлено: sing-box 1.12.3');
      setStatus('Готово');
    }, 2000);
  });

  $('#btnOpenModulesFolder').addEventListener('click', function () {
    setStatus('Папка модулей открыта в Проводнике.');
  });

  $('#btnApplyTgPort').addEventListener('click', function () {
    setStatus('Порт Telegram применён. Подключите Telegram по новой ссылке.');
  });

  $('#btnCopyTgLink').addEventListener('click', function () {
    setStatus('Ссылка подключения скопирована. Откройте её в Telegram.');
  });

  $$('#tgConnectBtn, #tgConnectBtn2').forEach(function (b) {
    b.addEventListener('click', function () {
      setStatus('Telegram открыт для подключения локального прокси.');
    });
  });

  $('#btnApplySocksRoute').addEventListener('click', function () {
    setStatus('Маршрут SOCKS5 применён'); log('Внешний SOCKS5 применён');
  });

  $('#btnSaveCert').addEventListener('click', function () {
    setStatus('Сохранён публичный сертификат NetCat.');
  });

  $('#scaleSlider').addEventListener('input', function (e) {
    $('#scaleLabel').textContent = e.target.value + '%';
  });

  $('#brightSlider').addEventListener('input', function (e) {
    var v = Number(e.target.value);
    $('#brightLabel').textContent = (v >= 0 ? '+' : '−') + Math.abs(v) + '%';
  });

  $('#btnSaveSettings').addEventListener('click', function () {
    setStatus('Готово'); log('Настройки сохранены');
  });

  $('#btnAutoSave').addEventListener('click', function () {
    setStatus('Готово'); log('Настройки автопроверки и автосмены сохранены');
  });

  $('#btnFrontTest').addEventListener('click', function () {
    var note = $('#frontTestNote');
    note.textContent = 'Проверяется TCP-подключение через прокси…';
    setTimeout(function () {
      note.textContent = 'TCP-подключение через прокси подтверждено.';
    }, 1000);
  });

  /* ---------- Оставшиеся действия кнопок и полей ---------- */

  $('#btnDeleteProfile').addEventListener('click', function () {
    /* В программе активный профиль удалить нельзя — без подтверждения */
    if ($('#profileSelect').selectedIndex === 0) {
      setStatus('Сначала остановите этот профиль.');
    } else {
      setStatus('Готово');
      log('Профиль удалён');
    }
  });

  $('#btnExplainRun').addEventListener('click', function () {
    var d = $('#explainDomain').value.trim();
    var note = $('#dlg-explain .dlg-note');
    note.textContent = (/youtube/i.test(d)
      ? 'Правило #2: youtube.com → YouTube Zapret (напрямую).'
      : 'Правило #3: category-ru → Напрямую; DNS физического адаптера.') +
      ' Это расчёт правил, не проверка сетевой доступности.';  });

  $('#btnPrioAdd').addEventListener('click', function () {
    var v = $('#prioValue').value.trim();
    if (!v) { setStatus('Проверьте домен или имя приложения.'); return; }
    var list = $('#prioList');
    if (list) {
      var dup = false;
      Array.prototype.forEach.call(list.querySelectorAll('.item-name'), function (n) {
        if (n.textContent.trim().toLowerCase() === v.toLowerCase()) dup = true;
      });
      if (dup) { setStatus('Такой приоритет уже есть в списке.'); return; }
      var base = list.querySelector('.item-card');
      if (base) {
        var row = base.cloneNode(true);
        row.querySelector('.item-name').textContent = v;
        var tag = row.querySelector('.tag');
        if (tag) tag.textContent = $('#prioType').selectedIndex === 1 ? 'Процесс' : 'Домен';
        var lim = row.querySelector('input');
        if (lim) lim.value = '';
        list.appendChild(row);
      }
    }
    $('#prioValue').value = '';
    setStatus('Приоритет добавлен: ' + v);
    log('Приоритет трафика добавлен: ' + v);
  });

  $('#btnGitHub').addEventListener('click', function () {
    setStatus('Открыт GitHub NetCat.');
  });

  $('#btnPin').addEventListener('click', function () {
    setStatus('sing-box 1.12.0 закреплён.');
    log('Закрепление: sing-box 1.12.0');
  });

  $('#btnFetchBridges').addEventListener('click', function () {
    setStatus('Получено obfs4-мостов от Tor Project: 12. Передача VPN проверяется отдельно.');
  });

  $('#btnApplyBridges').addEventListener('click', function () {
    setStatus('Мосты Tor применены');
    log('Мосты Tor применены');
  });

  $('#btnStartTor').addEventListener('click', function () {
    modules.tor = true; syncModuleUI();
    setStatus('Tor запускается…');
    log('Tor: запуск');
  });

  $('#btnRestartTor').addEventListener('click', function () {
    setStatus('Tor перезапущен');
    log('Tor: перезапуск');
  });

  $('#btnStopTor').addEventListener('click', function () {
    modules.tor = false; syncModuleUI();
    setStatus('Tor остановлен');
    log('Tor: остановлен');
  });

  $('#btnRestoreHidden').addEventListener('click', function () {
    setStatus('Восстановлено скрытых профилей: 3');
    log('Скрытые профили подписки восстановлены');
  });

  $('#btnUpdateSubNow').addEventListener('click', function () {
    setStatus('Подписка обновлена');
    log('Слияние подписки: получено 5; добавлено 0; обновлено 2; удалено 0; сохранено выбранных 3; отклонено 0; исключено пользователем 0.');
  });

  /* Сценарии YouTube/Discord: главная и вкладка Zapret — один настройка,
     меняем сразу в двух местах (как Mode в реальной программе) */
  function syncScenario(from) {
    var v = from.value;
    $$('[data-scenario="' + from.dataset.scenario + '"]').forEach(function (s) {
      if (s !== from) { s.value = v; refreshSelw(s); }
    });
    setStatus('Сценарий изменён. Нажмите «Применить сценарий».');
  }
  $$('[data-scenario]').forEach(function (s) {
    s.addEventListener('change', function () { syncScenario(s); });
  });

  /* Общий режим и режим на главной — одна настройка Mode */
  function syncMode(from) {
    var other = from === $('#modeSelect') ? $('#commonMode') : $('#modeSelect');
    if (other && other.value !== from.value) { other.value = from.value; refreshSelw(other); }
  }
  $('#modeSelect').addEventListener('change', function () { syncMode($('#modeSelect')); });
  $('#commonMode').addEventListener('change', function () { syncMode($('#commonMode')); });

  /* Профиль OpenVPN на главной */
  $('#ovpnHomeSelect').addEventListener('change', function () {
    setStatus('OpenVPN-профиль выбран. Доменные маршруты на вкладке «Маршрутизация».');
  });

  /* Чекбоксы с сохранением по клику */
  ['#autoTestChk', '#autoSwitchChk', '#autoUpdateChk', '#tgVpnDefault', '#tgSocksChk', '#prioChk'].forEach(function (sel) {
    var chk = $(sel);
    if (!chk) return;
    chk.addEventListener('change', function () {
      var names = {
        '#autoTestChk': 'Автотест профилей', '#autoSwitchChk': 'Автоматическая смена',
        '#autoUpdateChk': 'Автоустановка обновлений NetCat',
        '#tgVpnDefault': 'VPN для Telegram по умолчанию',
        '#tgSocksChk': 'Внешний SOCKS5 для Telegram', '#prioChk': 'Приоритизация трафика'
      };
      setStatus(names[sel] + (chk.checked ? ': включено' : ': выключено'));
    });
  });

  /* Внешний SOCKS5: поля неактивны без чекбокса */
  $('#tgSocksChk').addEventListener('change', function () {
    var on = $('#tgSocksChk').checked;
    $('#tgSocksHost').disabled = !on;
    $('#tgSocksPort').disabled = !on;
  });

  /* Профиль на главной: строка ProfileDetails follows выбор */
  $('#profileSelect').addEventListener('change', function () {
    var isOvpn = $('#profileSelect').value.indexOf('OpenVPN') !== -1;
    $('#profileDetails').textContent = isOvpn
      ? 'OpenVPN · корпоративный VPN'
      : 'VLESS · sing-box · прямое подключение к VPN';
  });

  /* TUN-переключатель статус описывает в общем обработчике тумблеров
     (ниже), иначе прям listener сработал бы до делегированного. */

  /* ============================================================
     КАСТОМНЫЕ ВЫПАДАЮЩИЕ СПИСКИ (ФИКС 4)
     Нативный <select class="sel"> скрывается, но остаётся в DOM:
     без JS страница рабочая, обработчики change получают события
     от компонента. Триггер + панель опций (fixed — не режется
     оверхлоу диалогов), закрытие по Esc/клику вне/прокрутке,
     навигация ↑↓/Enter/Home/End,selected — акцентом.
     ============================================================ */

  var openSelw = null;

  function refreshSelw(sel) {
    if (sel && sel._selw) {
      var w = sel._selw;
      var opt = sel.options[sel.selectedIndex];
      w.text.textContent = opt ? (opt.textContent.trim() || '—') : '—';
      w.text.classList.toggle('is-placeholder', !opt || !opt.textContent.trim());
    }
  }

  function selwClose() {
    if (!openSelw) return;
    var w = openSelw;
    openSelw = null;
    w.wrap.classList.remove('is-open');
    w.btn.setAttribute('aria-expanded', 'false');
    w.btn.removeAttribute('aria-activedescendant');
    if (w.pop && w.pop.parentNode) w.pop.parentNode.removeChild(w.pop);
    w.pop = null;
    w.active = -1;
  }

  function selwSetActive(w, i) {
    if (!w.pop) return;
    w.active = i;
    var opts = w.pop.children;
    for (var k = 0; k < opts.length; k++) {
      opts[k].classList.toggle('is-active', k === i);
    }
    if (i >= 0 && opts[i]) {
      w.btn.setAttribute('aria-activedescendant', opts[i].id);
      if (opts[i].scrollIntoView) opts[i].scrollIntoView({ block: 'nearest' });
    }
  }

  function selwPick(w, i) {
    var sel = w.sel;
    var changed = sel.selectedIndex !== i;
    sel.selectedIndex = i;
    selwClose();
    w.btn.focus();
    if (changed) sel.dispatchEvent(new Event('change', { bubbles: true }));
  }

  function selwOpen(w) {
    selwClose();
    var sel = w.sel;
    var pop = document.createElement('div');
    pop.className = 'selpop';
    pop.id = 'selpop-' + (++selwUid);
    pop.setAttribute('role', 'listbox');
    Array.prototype.forEach.call(sel.options, function (opt, i) {
      var o = document.createElement('div');
      o.className = 'selop';
      o.id = pop.id + '-o' + i;
      o.setAttribute('role', 'option');
      o.setAttribute('aria-selected', i === sel.selectedIndex ? 'true' : 'false');
      o.textContent = opt.textContent.trim() || '—';
      o.addEventListener('click', function (e) {
        e.stopPropagation();
        selwPick(w, i);
      });
      o.addEventListener('mousemove', function () { selwSetActive(w, i); });
      pop.appendChild(o);
    });
    document.body.appendChild(pop);
    w.pop = pop;
    w.wrap.classList.add('is-open');
    w.btn.setAttribute('aria-expanded', 'true');

    /* Позиция: под триггером; у нижнего края окна — вверх */
    var r = w.btn.getBoundingClientRect();
    pop.style.left = r.left + 'px';
    pop.style.width = r.width + 'px';
    var h = pop.getBoundingClientRect().height;
    var spaceBelow = window.innerHeight - r.bottom - 10;
    if (h + 10 > spaceBelow && r.top > h + 10) {
      pop.style.top = (r.top - h - 4) + 'px';
    } else {
      pop.style.top = (r.bottom + 4) + 'px';
    }
    selwSetActive(w, sel.selectedIndex);
    openSelw = w;
  }

  var selwUid = 0;

  function selwKeydown(w, e) {
    var isOpen = openSelw === w;
    var n = w.sel.options.length;
    if (e.key === 'Escape') {
      if (isOpen) { e.preventDefault(); e.stopPropagation(); selwClose(); }
      return;
    }
    if (!isOpen) {
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault();
        selwOpen(w);
      }
      return;   /* Enter/Space откроют триггер нативным click */
    }
    if (e.key === 'Enter' || e.key === ' ') {
      e.preventDefault();
      if (w.active >= 0) selwPick(w, w.active); else selwClose();
    } else if (e.key === 'ArrowDown') {
      e.preventDefault();
      selwSetActive(w, Math.min(n - 1, w.active + 1));
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      selwSetActive(w, Math.max(0, w.active - 1));
    } else if (e.key === 'Home') {
      e.preventDefault();
      selwSetActive(w, 0);
    } else if (e.key === 'End') {
      e.preventDefault();
      selwSetActive(w, n - 1);
    }
  }

  function initSelects() {
    $$('select.sel').forEach(function (sel) {
      if (sel._selw) return;
      var wrap = document.createElement('div');
      wrap.className = 'selw';
      if (sel.style.width) { wrap.style.width = sel.style.width; sel.style.width = ''; }
      if (sel.parentNode) sel.parentNode.insertBefore(wrap, sel);
      wrap.appendChild(sel);

      var btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'selt';
      btn.setAttribute('aria-haspopup', 'listbox');
      btn.setAttribute('aria-expanded', 'false');
      var aria = sel.getAttribute('aria-label');
      if (!aria && sel.id) {
        var l = document.querySelector('label[for="' + sel.id + '"]');
        if (l) aria = l.textContent.trim();
      }
      if (aria) btn.setAttribute('aria-label', aria);
      var text = document.createElement('span');
      text.className = 'selt-text';
      var caret = document.createElement('span');
      caret.className = 'selt-caret';
      caret.setAttribute('aria-hidden', 'true');
      caret.innerHTML = '<svg width="10" height="6" viewBox="0 0 10 6" fill="none" aria-hidden="true">' +
        '<path d="M1 1l4 4 4-4" stroke="currentColor" stroke-width="1.5" ' +
        'stroke-linecap="round" stroke-linejoin="round"/></svg>';
      btn.appendChild(text);
      btn.appendChild(caret);
      wrap.appendChild(btn);

      var w = { wrap: wrap, sel: sel, btn: btn, text: text, pop: null, active: -1 };
      sel._selw = w;
      refreshSelw(sel);

      btn.addEventListener('click', function (e) {
        e.stopPropagation();
        if (openSelw === w) selwClose(); else selwOpen(w);
      });
      btn.addEventListener('keydown', function (e) { selwKeydown(w, e); });
      sel.addEventListener('change', function () { refreshSelw(w); });
    });
  }

  /* Клик вне и прокрутка закрывают открытую панель опций */
  document.addEventListener('click', function (e) {
    if (!openSelw) return;
    if (openSelw.wrap.contains(e.target)) return;
    if (openSelw.pop && openSelw.pop.contains(e.target)) return;
    selwClose();
  });

  window.addEventListener('resize', selwClose);

  document.addEventListener('scroll', function () {
    if (openSelw) selwClose();
  }, true);

  /* ---------- Drag&drop правил маршрутизации (ФИКС 1) ----------
     Порядок строк = приоритет. Хват за grip у левого края
     (pointer-events: мышь и тач), подсветка места вставки,
     авто-пересчёт «№N» после любой перестановки. */

  var ruleList = $('#ruleList');

  function ruleCards() {
    if (!ruleList) return [];
    var out = [];
    for (var n = ruleList.firstElementChild; n; n = n.nextElementSibling) {
      if (n.classList && n.classList.contains('rule-card')) out.push(n);
    }
    return out;
  }

  function ruleName(card) {
    var n = card.querySelector('.item-name');
    return n ? n.textContent.trim() : 'правило';
  }

  function renumberRules() {
    if (!ruleList) return;
    ruleCards().forEach(function (card, i) {
      var p = card.querySelector('.rule-prio');
      if (p) p.textContent = '№' + (i + 1);
      var grip = card.querySelector('.rule-grip');
      if (grip) {
        grip.setAttribute('aria-label',
          'Переместить правило №' + (i + 1) + ': ' + ruleName(card) +
          '. Стрелки вверх и вниз меняют порядок.');
      }
    });
  }

  function selectRule(card) {
    if (!ruleList) return;
    ruleCards().forEach(function (c) {
      c.classList.toggle('is-selected', c === card);
    });
  }

  function moveRuleCard(card, to) {
    var cards = ruleCards();
    var from = cards.indexOf(card);
    if (from === -1 || to < 0 || to >= cards.length || to === from) return false;
    if (from < to) ruleList.insertBefore(card, cards[to].nextElementSibling);
    else ruleList.insertBefore(card, cards[to]);
    renumberRules();
    setStatus('Правило «' + ruleName(card) + '»: приоритет ' + (to + 1) + ' из ' + cards.length);
    log('Порядок правил изменён: «' + ruleName(card) + '» — позиция ' + (to + 1) + ' из ' + cards.length);
    return true;
  }

  /* Клик по карточке выбирает правило (для кнопок ↑/↓ тулбара) */
  if (ruleList) {
    ruleList.addEventListener('click', function (e) {
      if (e.target.closest('.selw, input, a')) return;
      var card = e.target.closest('.rule-card');
      if (card) selectRule(card);
    });

    /* Клавиатурная альтернатива: focus на ручке + ↑/↓ */
    ruleList.addEventListener('keydown', function (e) {
      if (e.key !== 'ArrowUp' && e.key !== 'ArrowDown') return;
      var grip = e.target.closest ? e.target.closest('.rule-grip') : null;
      if (!grip) return;
      e.preventDefault();
      var card = grip.closest('.rule-card');
      var cards = ruleCards();
      var i = cards.indexOf(card);
      var to = e.key === 'ArrowUp' ? i - 1 : i + 1;
      if (to < 0 || to >= cards.length) {
        setStatus(e.key === 'ArrowUp'
          ? 'Правило уже на первом месте.'
          : 'Правило уже на последнем месте.');
        return;
      }
      selectRule(card);
      moveRuleCard(card, to);
    });
  }

  /* Кнопки ↑/↓ тулбара перемещают выбранное правило */
  $$('[data-rule-move]').forEach(function (b) {
    b.addEventListener('click', function () {
      if (!ruleList) return;
      var sel = ruleList.querySelector('.rule-card.is-selected');
      if (!sel) { setStatus('Сначала выберите правило в списке.'); return; }
      var cards = ruleCards();
      var i = cards.indexOf(sel);
      var to = b.dataset.ruleMove === 'up' ? i - 1 : i + 1;
      if (to < 0 || to >= cards.length) {
        setStatus(b.dataset.ruleMove === 'up'
          ? 'Правило уже на первом месте.'
          : 'Правило уже на последнем месте.');
        return;
      }
      moveRuleCard(sel, to);
    });
  });

  /* Перетаскивание указателем (мышь + тач): схваченная карточка
     следует за курсором, остальные карточки динамически освобождают
     место вставки (live reorder + FLIP-анимации). */
  var ruleDrag = null;

  function clearDropMarks() {
    if (!ruleList) return;
    Array.prototype.slice.call(ruleList.querySelectorAll('.drop-before, .drop-after'))
      .forEach(function (c) {
        c.classList.remove('drop-before', 'drop-after');
      });
  }

  /* FLIP: остальные карточки плавно (180 мс, ease) занимают новые
     места. Схваченная карточка исключена — её позиция задаёт follow. */
  function flipRuleCards(mutate, except) {
    var cards = ruleCards().filter(function (c) { return c !== except; });
    if (reduceMotion) { mutate(); return; }
    var tops = cards.map(function (c) { return c.getBoundingClientRect().top; });
    mutate();
    cards.forEach(function (c, i) {
      var dy = tops[i] - c.getBoundingClientRect().top;
      if (!dy) return;
      c.style.transition = 'none';
      c.style.transform = 'translateY(' + dy + 'px)';
    });
    requestAnimationFrame(function () {
      requestAnimationFrame(function () {
        cards.forEach(function (c) {
          c.style.transition = 'transform 180ms ease';
          c.style.transform = '';
        });
      });
    });
    window.setTimeout(function () {
      cards.forEach(function (c) { c.style.transition = ''; });
    }, 320);
  }

  function onRuleDragMove(e) {
    if (!ruleDrag) return;
    if (!ruleDrag.moved) {
      if (Math.abs(e.clientY - ruleDrag.startY) < 4) return;
      ruleDrag.moved = true;
      ruleDrag.card.classList.add('is-dragging');
      document.body.classList.add('is-rule-dragging');
      selectRule(ruleDrag.card);
    }
    var card = ruleDrag.card;
    var y = e.clientY;

    /* Live reorder: при пересечении курсором середины соседней
       карточки схваченная карточка меняется с ней местами в DOM,
       а остальные плавно освобождают место вставки. Пауза 120 мс
       между перестановками гасит дребезг у границы. */
    var others = ruleCards().filter(function (c) { return c !== card; });
    var now = Date.now();
    if (now - ruleDrag.lastReorderAt > 120) {
      var want = others.length;
      for (var i = 0; i < others.length; i++) {
        var r = others[i].getBoundingClientRect();
        if (y < r.top + r.height / 2) { want = i; break; }
      }
      if (want !== ruleCards().indexOf(card)) {
        ruleDrag.lastReorderAt = now;
        flipRuleCards(function () {
          var ref = want >= others.length ? null : others[want];
          if (ref) ruleList.insertBefore(card, ref);
          else ruleList.appendChild(card);
        }, card);
      }
    }

    /* Follow: визуальная позиция карточки = курсор минус смещение
       захвата. layoutTop получаем вычитанием текущего transform. */
    var rect = card.getBoundingClientRect();
    var layoutTop = rect.top - ruleDrag.curY;
    ruleDrag.curY = (y - ruleDrag.grabOffsetY) - layoutTop;
    card.style.transform = 'translateY(' + ruleDrag.curY + 'px) scale(1.02)';

    /* Подсветка места вставки: пустой слот схваченной карточки
       в раскладке ограничен линиями от соседних карточек */
    clearDropMarks();
    var all = ruleCards();
    var idx = all.indexOf(card);
    if (all[idx - 1]) all[idx - 1].classList.add('drop-after');
    if (all[idx + 1]) all[idx + 1].classList.add('drop-before');
  }

  function onRuleDragEnd() {
    window.removeEventListener('pointermove', onRuleDragMove);
    window.removeEventListener('pointerup', onRuleDragEnd);
    window.removeEventListener('pointercancel', onRuleDragEnd);
    if (!ruleDrag) return;
    var d = ruleDrag;
    ruleDrag = null;
    var card = d.card;
    card.classList.remove('is-dragging');
    document.body.classList.remove('is-rule-dragging');
    clearDropMarks();
    if (!d.moved) { card.style.transform = ''; return; }
    /* Карточка встаёт на место: подъём плавно возвращается к нулю */
    if (reduceMotion) {
      card.style.transform = '';
    } else {
      card.style.transition = 'transform 180ms ease';
      card.style.transform = '';
      window.setTimeout(function () { card.style.transition = ''; }, 220);
    }
    renumberRules();
    var pos = ruleCards().indexOf(card) + 1;
    setStatus('Правило «' + ruleName(card) + '»: приоритет ' + pos + ' из ' + ruleCards().length);
    log('Порядок правил изменён: «' + ruleName(card) + '» — позиция ' + pos);
  }

  if (ruleList) {
    ruleList.addEventListener('pointerdown', function (e) {
      var grip = e.target.closest('.rule-grip');
      if (!grip) return;
      if (e.pointerType === 'mouse' && e.button !== 0) return;
      e.preventDefault();
      var card = grip.closest('.rule-card');
      if (!card) return;
      ruleDrag = {
        card: card,
        startY: e.clientY,
        moved: false,
        grabOffsetY: e.clientY - card.getBoundingClientRect().top,
        curY: 0,
        lastReorderAt: 0,
      };
      window.addEventListener('pointermove', onRuleDragMove);
      window.addEventListener('pointerup', onRuleDragEnd);
      window.addEventListener('pointercancel', onRuleDragEnd);
    });
  }

  /* ---------- Список приоритета трафика: перемещение и удаление ---------- */

  var prioList = $('#prioList');

  if (prioList) {
    prioList.addEventListener('click', function (e) {
      var btn = e.target.closest('button');
      if (!btn) return;
      var row = btn.closest('.item-card');
      if (!row) return;
      if (btn.classList.contains('prio-del')) {
        var name = row.querySelector('.item-name');
        prioList.removeChild(row);
        setStatus('Приоритет «' + (name ? name.textContent.trim() : '') + '» удалён из списка.');
        log('Приоритет удалён: ' + (name ? name.textContent.trim() : ''));
        return;
      }
      if (btn.classList.contains('prio-up') || btn.classList.contains('prio-down')) {
        var rows = [];
        for (var n = prioList.firstElementChild; n; n = n.nextElementSibling) rows.push(n);
        var i = rows.indexOf(row);
        var to = btn.classList.contains('prio-up') ? i - 1 : i + 1;
        if (to < 0 || to >= rows.length) {
          setStatus(btn.classList.contains('prio-up')
            ? 'Элемент уже на первом месте.'
            : 'Элемент уже на последнем месте.');
          return;
        }
        if (i < to) prioList.insertBefore(row, rows[to].nextElementSibling);
        else prioList.insertBefore(row, rows[to]);
        setStatus('Порядок приоритета изменён: «' +
          (row.querySelector('.item-name') || { textContent: '' }).textContent.trim() +
          '» — позиция ' + (to + 1) + ' из ' + rows.length);
      }
    });
  }

  /* ---------- Симуляция трея ---------- */

  var trayMenu = $('#trayMenu');
  var trayPill = $('#trayPill');

  function syncTrayChecks() {
    $$('.tray-item[data-tray]').forEach(function (item) {
      var key = item.dataset.tray;
      if (!(key in modules)) return;
      var tick = item.querySelector('.tick');
      if (tick) tick.textContent = modules[key] ? '✓' : '';
    });
  }

  function openTrayMenu() { trayMenu.hidden = false; }
  function closeTrayMenu() { trayMenu.hidden = true; }

  function showWindow() {
    win.classList.remove('is-min', 'is-exited');
    body.classList.remove('is-exited');
  }

  trayPill.addEventListener('click', function (e) {
    if (e.target.id === 'trayMenuBtn') return;
    closeTrayMenu();
    showWindow();
  });

  trayPill.addEventListener('contextmenu', function (e) {
    e.preventDefault();
    trayMenu.hidden ? openTrayMenu() : closeTrayMenu();
  });

  $('#trayMenuBtn').addEventListener('click', function (e) {
    e.stopPropagation();
    trayMenu.hidden ? openTrayMenu() : closeTrayMenu();
  });

  $$('.tray-item[data-tray]').forEach(function (item) {
    item.addEventListener('click', function () {
      var key = item.dataset.tray;
      if (key === 'open') { closeTrayMenu(); showWindow(); return; }
      if (key === 'exit') {
        closeTrayMenu();
        win.classList.add('is-exited');
        body.classList.add('is-exited');
        log('NetCat остановлен всеми компонентами');
        return;
      }
      toggleModule(key);
    });
  });

  document.addEventListener('click', function (e) {
    if (trayMenu.hidden) return;
    if (e.target.closest('#trayMenu') || e.target.closest('#trayPill')) return;
    closeTrayMenu();
  });

  /* ---------- Кнопки хрома окна ---------- */

  $('#btnMin').addEventListener('click', function () {
    win.classList.add('is-min');
    setStatus('Программа свёрнута в трей. Открыть — щелчком по значку в трее.');
  });

  $('#btnMax').addEventListener('click', function () {
    win.classList.toggle('is-max');
  });

  $('#btnClose').addEventListener('click', function () {
    var toTray = $('#traySwitch').classList.contains('is-on');
    if (toTray) {
      win.classList.add('is-min');
      setStatus('Программа свёрнута в трей. Открыть — щелчком по значку в трее.');
    } else {
      win.classList.add('is-exited');
      body.classList.add('is-exited');
      setStatus('Программа остановлена');
    }
  });

  /* ---------- Esc: верхний слой ---------- */

  document.addEventListener('keydown', function (e) {
    if (e.key !== 'Escape') return;
    if (!trayMenu.hidden) { closeTrayMenu(); return; }
    if (openSelw) { selwClose(); return; }
    if (!overlayRoot.hidden) closeDialog();
  });

  /* ---------- Демо по хэшу: #tab=…, #state=… ---------- */

  (function applyHash() {
    var m = {};
    (location.hash || '').replace(/^#/, '').split('&').forEach(function (pair) {
      var kv = pair.split('=');
      if (kv[0]) m[kv[0]] = decodeURIComponent(kv[1] || '');
    });
    if (m.tab) activateTab(m.tab);
    if (m.state && VpnStatus[m.state]) { state = m.state; renderState(); }
  })();

  /* ---------- Старт ---------- */

  initSelects();
  renumberRules();
  renderState();
  syncModuleUI();
})();
