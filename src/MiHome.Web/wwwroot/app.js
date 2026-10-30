/* 米家设备管理平台 —— 无框架前端
 * 设计原则：状态集中在 state，视图由 render() 重绘；控件类型完全来自后端下发的 MIoT-Spec 映射。
 */

const ICON = {
  overview: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="3" width="7" height="7" rx="1.6"/><rect x="14" y="3" width="7" height="7" rx="1.6"/><rect x="3" y="14" width="7" height="7" rx="1.6"/><rect x="14" y="14" width="7" height="7" rx="1.6"/></svg>',
  devices: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M9 3v5"/><path d="M15 3v5"/><path d="M6 8h12v4a6 6 0 0 1-12 0z"/><path d="M12 18v3"/></svg>',
  scenes: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M12 3v3"/><path d="M12 18v3"/><path d="M3 12h3"/><path d="M18 12h3"/><path d="m5.6 5.6 2.1 2.1"/><path d="m16.3 16.3 2.1 2.1"/><path d="m18.4 5.6-2.1 2.1"/><path d="m5.6 18.4 2.1-2.1"/><circle cx="12" cy="12" r="3.2"/></svg>',
  automation: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M13 2 4.5 13.5H11l-1 8.5 8.5-11.5H12z"/></svg>',
  settings: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.9l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-2.9 1.2V21a2 2 0 1 1-4 0v-.1A1.7 1.7 0 0 0 7 19.4a1.7 1.7 0 0 0-1.9.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1A1.7 1.7 0 0 0 3 15a1.7 1.7 0 0 0-1.6-1H1.3a2 2 0 1 1 0-4h.1A1.7 1.7 0 0 0 3 9a1.7 1.7 0 0 0-.3-1.9l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1A1.7 1.7 0 0 0 7 4.6h.1A1.7 1.7 0 0 0 8.7 3V2.9a2 2 0 1 1 4 0V3a1.7 1.7 0 0 0 2.9 1.2l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1A1.7 1.7 0 0 0 21 9v.1a1.7 1.7 0 0 0 1.6 1h.1a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.6 1z"/></svg>',
  light: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M9 18h6"/><path d="M10 21h4"/><path d="M12 3a6 6 0 0 0-3.5 10.9c.5.4.8 1 .8 1.6V16h5.4v-.5c0-.6.3-1.2.8-1.6A6 6 0 0 0 12 3z"/></svg>',
  switch: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M9 3v5"/><path d="M15 3v5"/><path d="M6 8h12v3a6 6 0 0 1-12 0z"/><path d="M12 17v4"/></svg>',
  sensor: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M14 14.8V5a2 2 0 1 0-4 0v9.8a4 4 0 1 0 4 0z"/><path d="M12 9v5"/></svg>',
  curtain: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M3 4h18"/><path d="M5 4c0 8 1 12 3 16"/><path d="M19 4c0 8-1 12-3 16"/><path d="M12 4v16"/></svg>',
  unknown: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M21 8.5 12 3 3 8.5v7L12 21l9-5.5z"/><path d="M3 8.5 12 14l9-5.5"/><path d="M12 14v7"/></svg>',
  close: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"><path d="m6 6 12 12M18 6 6 18"/></svg>',
  star: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linejoin="round"><path d="m12 3 2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z"/></svg>',
  starFill: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="m12 3 2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z"/></svg>',
  play: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M8 5.5v13l11-6.5z"/></svg>',
  plus: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"><path d="M12 5v14M5 12h14"/></svg>',
  trash: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M4 7h16"/><path d="M9 7V4h6v3"/><path d="M6 7l1 13h10l1-13"/></svg>',
  edit: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M4 20h4l10-10-4-4L4 16z"/><path d="m13 5 4 4"/></svg>',
  wifi: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"><path d="M4 9a13 13 0 0 1 16 0"/><path d="M7 12.5a9 9 0 0 1 10 0"/><path d="M10 16a4.5 4.5 0 0 1 4 0"/><circle cx="12" cy="19" r="1" fill="currentColor"/></svg>',
  cloud: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M7 18a4 4 0 0 1 .5-8A6 6 0 0 1 19 11a3.5 3.5 0 0 1-.5 7z"/></svg>',
  home: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="m3 10 9-7 9 7v10a1 1 0 0 1-1 1h-5v-7H9v7H4a1 1 0 0 1-1-1z"/></svg>',
};

const NAV = [
  { id: 'overview', label: '概览', icon: 'overview' },
  { id: 'devices', label: '设备', icon: 'devices' },
  { id: 'scenes', label: '场景', icon: 'scenes' },
  { id: 'automation', label: '自动化', icon: 'automation' },
  { id: 'settings', label: '设置', icon: 'settings' },
];

const OP_LABELS = { eq: '等于', ne: '不等于', gt: '大于', gte: '大于等于', lt: '小于', lte: '小于等于', changed: '发生变化' };
const CHANNEL_LABELS = { CentralMqtt: '中枢网关', LanMiio: '局域网', CloudHttp: '米家云', CloudMqtt: '云推送', Demo: '演示', '—': '离线' };

const state = {
  auth: null,
  session: null,
  view: 'overview',
  overview: null,
  devices: [],
  scenes: [],
  rules: [],
  events: [],
  diagnostics: null,
  discover: null,
  panelDid: null,
  panel: null,
  panelCache: {},
  history: null,
  historyHours: 24,
  notify: null,
  editing: false,
  search: '',
  room: '',
  qr: null,
  qrTimer: null,
  actionBusy: false,
};

let ruleDraft = null;

// ------------------------------------------------------------------ 基础

const $ = (sel, root = document) => root.querySelector(sel);
const viewEl = $('#view');
const drawerEl = $('#drawer');
const modalHost = $('#modalHost');
const toastsEl = $('#toasts');
const navEl = $('#nav');
const liveEl = $('#live');

function esc(value) {
  return String(value ?? '').replace(/[&<>"']/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[ch]));
}

async function api(path, options = {}) {
  const init = { method: options.method || 'GET', headers: {} };
  if (options.body !== undefined) {
    init.headers['Content-Type'] = 'application/json';
    init.body = JSON.stringify(options.body);
  }
  const res = await fetch(path, init);
  const text = await res.text();
  let data = null;
  if (text) {
    try { data = JSON.parse(text); } catch { data = text; }
  }
  if (!res.ok) {
    // 先分清是「没通过访问令牌」还是「米家账号失效」：前者要停在令牌页
    if (data && data.code === 'token_required') {
      renderTokenGate();
    } else if (res.status === 401 && state.session) {
      state.session.loggedIn = false;
      renderLogin('登录状态已失效，请重新扫码');
    }
    throw new Error((data && data.error) || `请求失败（${res.status}）`);
  }
  return data;
}

function toast(message, kind = '') {
  const el = document.createElement('div');
  el.className = `toast ${kind}`;
  el.textContent = message;
  toastsEl.appendChild(el);
  setTimeout(() => el.remove(), kind === 'error' ? 5200 : 2600);
}

function timeText(iso) {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '';
  return d.toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit' });
}

function fmtNumber(n) {
  if (typeof n !== 'number' || Number.isNaN(n)) return String(n);
  if (Number.isInteger(n)) return String(n);
  return String(Number(n.toFixed(2)));
}

function fmtValue(prop, value) {
  if (value === null || value === undefined) return '—';
  if (prop && prop.options && prop.options.length) {
    const opt = prop.options.find(o => String(o.value) === String(value));
    if (opt) return opt.label;
  }
  if (typeof value === 'boolean') return value ? '开' : '关';
  if (typeof value === 'number') return `${fmtNumber(value)}${prop && prop.unit ? ' ' + prop.unit : ''}`;
  return String(value);
}

function hexOf(value) {
  const n = Number(value) || 0;
  return `#${n.toString(16).padStart(6, '0').slice(-6)}`;
}

function deviceIcon(category) {
  const c = String(category || '');
  let key = 'unknown';
  if (c.includes('light')) key = 'light';
  else if (c.includes('sensor')) key = 'sensor';
  else if (c.includes('curtain') || c.includes('cover') || c.includes('window')) key = 'curtain';
  else if (c.includes('outlet') || c.includes('switch') || c.includes('plug')) key = 'switch';
  const cls = key === 'unknown' ? '' : key;
  return `<div class="dev-icon ${cls}">${ICON[key]}</div>`;
}

function channelLabel(channel) {
  return CHANNEL_LABELS[channel] || channel || '—';
}

function findDevice(did) {
  return state.devices.find(d => d.did === did);
}

function displayName(did) {
  const d = findDevice(did);
  return d ? d.displayName : did;
}

// ------------------------------------------------------------------ 启动

// ------------------------------------------------------------------ 访问令牌

function renderTokenGate(message) {
  document.body.classList.add('auth');
  stopQrPolling();
  viewEl.innerHTML = `
    <div class="login-wrap">
      <div class="login-card">
        <div class="brand">
          <div class="brand-mark">米</div>
          <div class="brand-text"><strong>米家</strong><span>设备管理平台</span></div>
        </div>
        <h1>需要访问令牌</h1>
        <p>
          平台监听在对外地址上，必须带令牌访问。令牌见启动服务的控制台输出，
          也保存在数据目录的 <span class="mono">access.json</span> 里。
        </p>
        <div class="token-field">
          <label for="tokenInput">访问令牌</label>
          <div class="row">
            <input id="tokenInput" type="password" autocomplete="current-password" spellcheck="false" placeholder="粘贴启动时显示的令牌">
            <button class="btn primary" data-act="token-login">进入</button>
          </div>
        </div>
        <div class="qr-hint" id="tokenHint">${esc(message || '')}</div>
      </div>
    </div>`;

  const input = $('#tokenInput');
  if (input) {
    input.addEventListener('keydown', event => {
      if (event.key === 'Enter') {
        event.preventDefault();
        submitToken();
      }
    });
    input.focus();
  }
}

async function submitToken() {
  const input = $('#tokenInput');
  const hint = $('#tokenHint');
  if (!input || !hint) return;

  const token = input.value.trim();
  if (!token) {
    hint.style.color = 'var(--danger)';
    hint.textContent = '请先输入令牌';
    return;
  }

  hint.style.color = '';
  hint.textContent = '正在验证…';
  try {
    await api('/api/auth/login', { method: 'POST', body: { token } });
    input.value = '';
    await boot();
  } catch (err) {
    hint.style.color = 'var(--danger)';
    hint.textContent = err.message;
    input.select();
  }
}

async function boot() {
  try {
    state.auth = await api('/api/auth/status');
  } catch {
    state.auth = null;
  }

  // 平台对外监听时必须先过令牌这一关，否则任何能连上端口的人都能开关设备
  if (state.auth && state.auth.required && !state.auth.authenticated) {
    renderTokenGate();
    return;
  }

  try {
    state.session = await api('/api/session');
  } catch (err) {
    viewEl.innerHTML = `<div class="empty"><b>无法连接平台服务</b>${esc(err.message)}</div>`;
    return;
  }

  if (!state.session.loggedIn) {
    renderLogin();
    return;
  }

  document.body.classList.remove('auth');
  await loadAll();
  connectEvents();
}

async function loadAll() {
  viewEl.innerHTML = `<div class="empty"><b>正在读取米家设备…</b>首次加载需要下载设备规格，请稍候</div>`;
  renderNav();
  try {
    const [overview, devices, scenes, rules] = await Promise.all([
      api('/api/overview'),
      api('/api/devices'),
      api('/api/scenes').catch(() => []),
      api('/api/rules'),
    ]);
    state.overview = overview;
    state.devices = devices;
    state.scenes = scenes;
    state.rules = rules;
    state.events = (overview.recentEvents || []).slice().reverse();
    render();
  } catch (err) {
    viewEl.innerHTML = `<div class="empty"><b>加载失败</b>${esc(err.message)}<div style="margin-top:14px"><button class="btn" data-act="reload">重试</button></div></div>`;
  }
}

// ------------------------------------------------------------------ 登录

function renderLogin(message) {
  document.body.classList.add('auth');
  stopQrPolling();
  viewEl.innerHTML = `
    <div class="login-wrap">
      <div class="login-card">
        <div class="brand">
          <div class="brand-mark">米</div>
          <div class="brand-text"><strong>米家</strong><span>设备管理平台</span></div>
        </div>
        <h1>扫码登录米家账号</h1>
        <p>用米家 App 扫描下方二维码确认登录。凭据只保存在本机，平台不会上传任何数据。</p>
        <div class="qr-box" id="qrBox"><span class="muted">点击下方按钮获取二维码</span></div>
        <div class="qr-hint" id="qrHint">${esc(message || '')}</div>
        <div class="login-actions">
          <button class="btn primary" data-act="start-qr">获取二维码</button>
          <button class="btn ghost" data-act="recheck">已登录，刷新</button>
        </div>
      </div>
    </div>`;
}

async function startQrLogin() {
  const box = $('#qrBox');
  const hint = $('#qrHint');
  hint.textContent = '正在获取二维码…';
  try {
    const qr = await api('/api/session/qr', { method: 'POST' });
    if (qr.status === 'success') {
      hint.textContent = '登录有效，正在载入…';
      await boot();
      return;
    }
    box.innerHTML = qr.qrSvg;
    hint.textContent = '等待扫码…';
    state.qr = qr.sessionId;
    startQrPolling();
  } catch (err) {
    hint.textContent = err.message;
    hint.style.color = 'var(--danger)';
  }
}

function startQrPolling() {
  stopQrPolling();
  state.qrTimer = setInterval(async () => {
    if (!state.qr) return;
    try {
      const res = await api(`/api/session/qr/${state.qr}`);
      if (res.status === 'success') {
        stopQrPolling();
        $('#qrHint').textContent = '登录成功，正在载入设备…';
        await boot();
      } else if (res.status === 'failed' || res.status === 'expired') {
        stopQrPolling();
        $('#qrHint').textContent = res.message || '登录失败，请重新获取二维码';
      }
    } catch { /* 忽略瞬时错误 */ }
  }, 2000);
}

function stopQrPolling() {
  if (state.qrTimer) {
    clearInterval(state.qrTimer);
    state.qrTimer = null;
  }
}

// ------------------------------------------------------------------ 导航与渲染

function renderNav() {
  const o = state.overview || {};
  const badges = {
    devices: state.devices.length || '',
    scenes: state.scenes.length || '',
    automation: state.rules.length || '',
  };

  navEl.innerHTML = NAV.map(item => `
    <button class="nav-item ${state.view === item.id ? 'active' : ''}" data-act="nav" data-view="${item.id}">
      ${ICON[item.icon]}<span>${item.label}</span>
      ${badges[item.id] ? `<span class="badge">${badges[item.id]}</span>` : ''}
    </button>`).join('');

  const logged = state.session && (state.session.loggedIn || state.session.demo);
  $('#sideFoot').innerHTML = `
    <div class="side-row"><span class="dot ${logged ? 'ok' : ''}"></span><b>${state.session && state.session.demo ? '演示模式' : logged ? '已连接米家云' : '未登录'}</b></div>
    <div class="side-row">${ICON.wifi}<span>${esc((state.overview && state.overview.gateway) || '通道待命')}</span></div>
    <div class="side-row"><span class="muted" style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap">${esc((state.session && state.session.dataDirectory) || '')}</span></div>`;
}

function render() {
  renderNav();
  $('#searchBox').classList.toggle('show', state.view === 'devices');

  const meta = {
    overview: ['概览', '家庭设备状态与最近动态'],
    devices: ['设备', '按房间浏览与快速控制'],
    scenes: ['场景', '米家手动场景，可本地执行'],
    automation: ['自动化', '用属性与定时驱动设备'],
    settings: ['设置', '登录、设备自定义与通道诊断'],
  }[state.view];

  $('#pageTitle').textContent = meta[0];
  $('#pageSub').textContent = meta[1];

  if (state.view === 'overview') viewEl.innerHTML = overviewHtml();
  else if (state.view === 'devices') viewEl.innerHTML = devicesHtml();
  else if (state.view === 'scenes') viewEl.innerHTML = scenesHtml();
  else if (state.view === 'automation') viewEl.innerHTML = rulesHtml();
  else if (state.view === 'settings') {
    viewEl.innerHTML = settingsHtml();
    loadDiagnostics();
    loadNotifications();
  }
}

function setView(view) {
  state.view = view;
  if (view !== 'devices') state.search = '';
  const input = $('#search');
  if (input) input.value = state.search;
  render();
}

// ------------------------------------------------------------------ 概览

function statCard(label, value, sub, icon) {
  return `<div class="stat">
    <div class="glyph">${ICON[icon]}</div>
    <div class="k">${label}</div>
    <div class="v">${value}</div>
    <div class="s">${sub}</div>
  </div>`;
}

function overviewHtml() {
  const o = state.overview;
  if (!o) return `<div class="empty"><b>暂无数据</b>稍后会自动刷新</div>`;

  const favorites = o.cards.filter(c => c.favorite);
  const cards = (favorites.length ? favorites : o.cards).slice(0, 8);

  return `
    <div class="stats">
      ${statCard('设备', `${o.devices}`, `${o.online} 台在线 · ${o.rooms ? o.rooms + ' 个房间' : '未设置房间'}`, 'devices')}
      ${statCard('场景', `${o.scenes}`, `${o.localScenes} 个可在本地执行`, 'scenes')}
      ${statCard('自动化', `${o.enabledRules}<small>/ ${o.rules}</small>`, o.rules ? `已启用 ${o.enabledRules} 条规则` : '还没有规则', 'automation')}
      ${statCard('通道', esc(o.gateway || '米家云'), o.favorites ? `${o.favorites} 台收藏设备` : '本地优先，云端兜底', 'wifi')}
    </div>

    <div class="overview-grid" style="margin-top:22px">
      <div>
        <div class="section-title">
          <h2>${favorites.length ? '收藏设备' : '全部设备'}</h2>
          <span class="hint">${cards.length} 台 · 点击卡片打开面板</span>
        </div>
        ${cards.length ? `<div class="device-grid">${cards.map(deviceCardHtml).join('')}</div>` : emptyHtml('还没有设备', '登录后会自动同步米家设备')}
      </div>

      <div class="card" style="overflow:hidden">
        <div class="section-title" style="margin:0;padding:15px 16px 10px">
          <h2>最近动态</h2><span class="hint">实时</span>
        </div>
        <div class="timeline" id="timeline">${timelineHtml()}</div>
      </div>
    </div>`;
}

function timelineHtml() {
  const events = state.events.slice(0, 24);
  if (!events.length) {
    return `<div style="padding:22px 16px;color:var(--muted);font-size:12.5px">还没有事件。设备状态变化会实时出现在这里。</div>`;
  }

  return events.map(ev => {
    const isRule = ev.kind === 'Rule';
    const text = eventText(ev);
    return `<div class="tl-item ${isRule ? 'rule' : ''}">
      <span class="t">${timeText(ev.timestamp)}</span>
      <span class="m">${text}</span>
    </div>`;
  }).join('');
}

function eventText(ev) {
  const name = esc(ev.deviceName || ev.did || '平台');
  if (ev.kind === 'PropertyChanged') {
    const label = esc(ev.label || ev.property || `${ev.siid}.${ev.piid}`);
    return `<b>${name}</b> ${label} <span class="v">${esc(fmtValue(null, ev.value))}</span>`;
  }
  if (ev.kind === 'Online') return `<b>${name}</b> 上线`;
  if (ev.kind === 'Offline') return `<b>${name}</b> 离线`;
  if (ev.kind === 'Event') return `<b>${name}</b> 触发事件`;
  return esc(ev.message || ev.kind);
}

function emptyHtml(title, hint) {
  return `<div class="empty"><b>${esc(title)}</b>${esc(hint)}</div>`;
}

function deviceCardHtml(d) {
  const hasToggle = d.primaryProperty && d.primarySiid !== null && d.primarySiid !== undefined;
  const on = d.primaryValue === true;
  const headline = d.headline ? `<span class="headline">${esc(d.headline)}</span>` : '';

  return `<article class="device-card ${d.online ? '' : 'offline'}" data-act="open" data-did="${esc(d.did)}">
    <div class="row">
      ${deviceIcon(d.category)}
      <div style="min-width:0;flex:1">
        <h3>${d.favorite ? '<span style="color:#f5a524">★</span>' : ''}${esc(d.displayName)}</h3>
        <p class="sub">${esc(d.room || d.model)}</p>
      </div>
      ${hasToggle ? `<button class="switch ${on ? 'on' : ''}" data-act="toggle" data-did="${esc(d.did)}" data-siid="${d.primarySiid}" data-piid="${d.primaryPiid}" data-next="${on ? 0 : 1}" aria-label="开关"><span></span></button>` : ''}
    </div>
    <div class="foot">
      <span class="dot ${d.online ? 'ok' : 'off'}"></span>
      <span>${d.online ? '在线' : '离线'}</span>
      ${headline}
      ${!headline && d.lastChannel ? `<span class="chip" style="margin-left:auto">${esc(channelLabel(d.lastChannel))}</span>` : ''}
    </div>
  </article>`;
}

// ------------------------------------------------------------------ 设备页

function devicesHtml() {
  const rooms = [...new Set(state.devices.map(d => d.room || '未分组'))];
  const term = state.search.trim().toLowerCase();

  const filtered = state.devices.filter(d => {
    if (state.room && (d.room || '未分组') !== state.room) return false;
    if (!term) return true;
    return [d.displayName, d.name, d.room, d.model].filter(Boolean).some(v => String(v).toLowerCase().includes(term));
  });

  const grouped = filtered.reduce((acc, d) => {
    const room = d.room || '未分组';
    (acc[room] = acc[room] || []).push(d);
    return acc;
  }, {});

  const filters = [`<button class="filter ${state.room ? '' : 'active'}" data-act="filter" data-room="">全部 ${state.devices.length}</button>`]
    .concat(rooms.map(r => `<button class="filter ${state.room === r ? 'active' : ''}" data-act="filter" data-room="${esc(r)}">${esc(r)}</button>`))
    .join('');

  return `<div class="toolbar">
      <div class="filters">${filters}</div>
      <button class="btn small ghost" data-act="refresh-values" style="margin-left:auto">刷新状态</button>
    </div>
    ${filtered.length === 0 ? emptyHtml('没有匹配的设备', '换个关键字或房间筛选试试') : Object.entries(grouped).map(([room, list]) => `
      <div class="room-title">${esc(room)} · ${list.length}</div>
      <div class="device-grid">${list.map(deviceCardHtml).join('')}</div>`).join('')}`;
}

// ------------------------------------------------------------------ 设备面板

async function openPanel(did) {
  state.panelDid = did;
  state.editing = false;
  state.history = null;
  drawerEl.classList.remove('hidden');
  drawerEl.innerHTML = `<div class="drawer-body"><div class="empty" style="margin-top:20px"><b>正在读取设备状态…</b>${esc(displayName(did))}</div></div>`;

  try {
    const panel = await api(`/api/devices/${encodeURIComponent(did)}?refresh=true`);
    state.panel = panel;
    state.panelCache[did] = panel;
    renderPanel();
    loadHistory(did);
  } catch (err) {
    drawerEl.innerHTML = `<div class="drawer-head"><h2>${esc(displayName(did))}</h2><button class="icon-btn" data-act="close-drawer">${ICON.close}</button></div>
      <div class="drawer-body"><div class="empty"><b>读取失败</b>${esc(err.message)}</div></div>`;
  }
}

function renderPanel() {
  const p = state.panel;
  if (!p) return;

  drawerEl.innerHTML = `
    <div class="drawer-head">
      <div style="flex:1;min-width:0">
        <h2>${esc(p.displayName)}</h2>
        <div class="meta">
          <span class="dot ${p.online ? 'ok' : 'off'}"></span>
          <span>${p.online ? '在线' : '离线'}</span>
          <span>·</span><span>${esc(p.model)}</span>
          ${p.room ? `<span>·</span><span>${esc(p.room)}</span>` : ''}
          ${p.lastChannel ? `<span class="chip">${esc(channelLabel(p.lastChannel))}</span>` : ''}
        </div>
      </div>
      <button class="icon-btn star ${p.favorite ? 'on' : ''}" data-act="favorite" title="收藏">${p.favorite ? ICON.starFill : ICON.star}</button>
      <button class="icon-btn" data-act="close-drawer" title="关闭">${ICON.close}</button>
    </div>
    <div class="drawer-body">
      ${state.editing ? editFormHtml(p) : panelBodyHtml(p)}
    </div>
    <div class="drawer-foot">
      <button class="btn small" data-act="refresh-panel">刷新</button>
      <button class="btn small" data-act="edit-device">${state.editing ? '返回控制' : '编辑名称与房间'}</button>
      <span class="muted" style="margin-left:auto;font-size:11.5px">${p.specLoadedAt ? '更新于 ' + timeText(new Date(p.specLoadedAt).toISOString()) : ''}</span>
    </div>`;
}

function editFormHtml(p) {
  return `<div class="form-grid" style="margin-top:18px">
    <div class="field"><label>显示名称</label><input type="text" id="edAlias" value="${esc(p.displayName)}" placeholder="${esc(p.name)}"></div>
    <div class="field"><label>房间</label><input type="text" id="edRoom" value="${esc(p.room || '')}" placeholder="客厅 / 卧室 / 书房"></div>
    <div class="field"><label>备注</label>
      <div class="muted" style="font-size:12px;line-height:1.7">
        名称与房间只保存在本平台（platform.json），不会改动米家 App 里的设备。<br>
        收藏后设备会出现在概览页。
      </div>
    </div>
  </div>`;
}

function panelBodyHtml(p) {
  let body = servicesHtml(p);

  if (p.sensors && p.sensors.length) {
    const chips = p.sensors
      .filter(s => s.value !== null && s.value !== undefined)
      .slice(0, 5)
      .map(s => `<div class="sensor-chip"><div class="k">${esc(s.label)}</div><div class="v">${esc(fmtValue(s, s.value))}</div></div>`)
      .join('');
    if (chips) {
      body = `<div class="sensors">${chips}</div>` + body;
    }
  }

  return body + `<section class="history" id="historyBox">${historyInnerHtml()}</section>`;
}

function servicesHtml(p) {
  if (!p.services.length) {
    return emptyHtml('这台设备没有可操作的属性', '规格里只有只读信息，或规格尚未加载');
  }

  return p.services.map(service => {
    const props = service.properties.map(propHtml).join('');
    const actions = service.actions.length
      ? `<div class="actions-row">${service.actions.map(a =>
          `<button class="btn small" data-act="run-action" data-did="${esc(p.did)}" data-siid="${a.siid}" data-aiid="${a.aiid}" data-name="${esc(a.label)}">${esc(a.label)}</button>`).join('')}</div>`
      : '';
    if (!props && !actions) return '';
    return `<section class="service">
      <h3>${esc(service.label)}</h3>
      ${props}${actions}
    </section>`;
  }).join('');
}

function propHtml(prop) {
  const key = `${prop.siid}.${prop.piid}`;
  const label = `<div class="label">${esc(prop.label)}${prop.writable ? '' : '<small>只读</small>'}</div>`;
  return `<div class="prop" data-pk="${key}">
    ${label}
    <div class="control">${controlHtml(prop)}</div>
  </div>`;
}

function controlHtml(prop) {
  const value = prop.value;
  const attrs = `data-act="set" data-siid="${prop.siid}" data-piid="${prop.piid}" data-kind="${prop.kind}"`;

  if (prop.kind === 'switch') {
    return `<button class="switch ${value === true ? 'on' : ''}" ${attrs} data-next="${value === true ? 0 : 1}" ${prop.writable ? '' : 'disabled'}><span></span></button>
      <span class="readonly-value">${value === true ? '已开启' : value === false ? '已关闭' : '—'}</span>`;
  }

  if (prop.kind === 'range') {
    const min = prop.min ?? 0;
    const max = prop.max ?? 100;
    const step = prop.step && prop.step > 0 ? prop.step : 1;
    const v = typeof value === 'number' ? value : min;
    return `<input type="range" min="${min}" max="${max}" step="${step}" value="${v}" ${attrs} ${prop.writable ? '' : 'disabled'}>
      <output>${esc(fmtValue(prop, value))}</output>`;
  }

  if (prop.kind === 'enum') {
    const options = prop.options || [];
    const buttons = options.map((o, i) =>
      `<button class="${String(o.value) === String(value) ? 'on' : ''}" ${attrs} data-idx="${i}" ${prop.writable ? '' : 'disabled'}>${esc(o.label)}</button>`).join('');
    return `<div class="segmented" data-pk="${prop.siid}.${prop.piid}">${buttons}</div>`;
  }

  if (prop.kind === 'color') {
    return `<input type="color" value="${hexOf(value)}" ${attrs} ${prop.writable ? '' : 'disabled'}>
      <span class="readonly-value mono">${hexOf(value).toUpperCase()}</span>`;
  }

  if (prop.kind === 'number') {
    return `<input type="number" value="${value ?? ''}" ${attrs} style="width:110px" ${prop.writable ? '' : 'disabled'}>
      ${prop.unit ? `<span class="muted">${esc(prop.unit)}</span>` : ''}`;
  }

  if (prop.kind === 'text') {
    return `<input type="text" value="${esc(value ?? '')}" ${attrs} ${prop.writable ? '' : 'disabled'}>`;
  }

  return `<span class="readonly-value">${esc(fmtValue(prop, value))}</span>`;
}

// ------------------------------------------------------------------ 趋势

const HISTORY_RANGES = [[6, '6 小时'], [24, '24 小时'], [168, '7 天']];

function intervalText(seconds) {
  const s = Number(seconds) || 0;
  if (s < 60) return `${Math.max(1, Math.round(s))} 秒`;
  if (s < 3600) return `${Math.round(s / 60)} 分钟`;
  return `${Math.round(s / 3600)} 小时`;
}

async function loadHistory(did, hours) {
  const span = hours || state.historyHours;
  state.historyHours = span;
  try {
    const data = await api(`/api/history/${encodeURIComponent(did)}?hours=${span}`);
    if (state.panelDid !== did) return;     // 用户已经切到别的设备，别把旧曲线画上去
    state.history = data;
  } catch (err) {
    if (state.panelDid !== did) return;
    state.history = { did, enabled: true, series: [], intervalSeconds: 300, retentionDays: 7, from: null, to: null };
    toast(`曲线读取失败：${err.message}`, 'error');
  }

  const box = $('#historyBox');
  if (box) box.innerHTML = historyInnerHtml();
}

function historyInnerHtml() {
  const h = state.history;
  const ranges = HISTORY_RANGES
    .map(([hours, label]) => `<button class="filter ${state.historyHours === hours ? 'active' : ''}" data-act="history-range" data-hours="${hours}">${label}</button>`)
    .join('');

  const head = `<div class="trend-head-row"><h3>趋势</h3>
    <div class="filters">${ranges}</div>
    ${h && h.did && h.series && h.series.length
      ? `<a class="btn small ghost export-link" href="/api/history/${encodeURIComponent(h.did)}/export?hours=${state.historyHours}" download title="导出当前时间窗的原始采样（不降采样）">导出 CSV</a>`
      : ''}
  </div>`;

  if (!h || !state.panel || h.did !== state.panel.did) {
    return `${head}<div class="muted" style="font-size:12.5px">正在载入曲线…</div>`;
  }

  if (!h.enabled) {
    return `${head}<div class="muted" style="font-size:12.5px">历史采样已关闭：启动时加了 <code>--no-history</code>，去掉即可开始记录。</div>`;
  }

  if (!h.series || !h.series.length) {
    return `${head}<div class="muted" style="font-size:12.5px">
      还没有曲线数据。平台每 ${esc(intervalText(h.intervalSeconds))}采样一次，只记录数值型属性
      （开关量、枚举、颜色不画线），刚启动时等一个采样周期就会出现。</div>`;
  }

  const note = trendNote(h);
  return `${head}${h.series.map(seriesCard).join('')}<div class="trend-note">${esc(note)}</div>`;
}

/* 说明行用「实际数据跨度」而不是查询窗口：窗口是 24 小时、库里只有 6 小时数据时，
 * 写窗口时间会让人以为曲线丢了半截。 */
function trendNote(h) {
  const points = h.series[0].points || [];
  const from = points.length ? points[0].t : null;
  const to = points.length ? points[points.length - 1].t : null;
  const withDate = from !== null && to !== null && to - from > 20 * 3600 * 1000;
  const span = from === null ? '' : ` · ${stampText(from, withDate)} – ${stampText(to, withDate)}`;
  return `每 ${intervalText(h.intervalSeconds)}采样 · 保留 ${h.retentionDays} 天${span}`;
}

function stampText(ms, withDate) {
  const d = new Date(ms);
  if (Number.isNaN(d.getTime())) return '';
  const time = d.toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit' });
  return withDate ? `${d.getMonth() + 1}/${d.getDate()} ${time}` : time;
}

function seriesCard(series) {
  const unit = series.unit ? ` ${series.unit}` : '';
  const change = Number(series.change) || 0;
  const arrow = Math.abs(change) < 0.005 ? '—' : change > 0 ? '↑' : '↓';
  const last = series.last === null || series.last === undefined ? series.points[series.points.length - 1].v : series.last;

  return `<div class="trend">
    <div class="trend-head">
      <span class="trend-name">${esc(series.label)}</span>
      <span class="trend-last">${esc(fmtNumber(last))}${esc(unit)}</span>
      <span class="trend-delta">${arrow} ${esc(fmtNumber(Math.abs(change)))}${esc(unit)}</span>
    </div>
    ${sparkSvg(series)}
    <div class="trend-foot">
      <span>最小 ${esc(fmtNumber(series.min))}${esc(unit)}</span>
      <span>平均 ${esc(fmtNumber(series.avg))}${esc(unit)}</span>
      <span>最大 ${esc(fmtNumber(series.max))}${esc(unit)}</span>
    </div>
  </div>`;
}

/* 折线用内联 SVG 画：没有图表库，也没有构建链，一个 path 足够表达一条曲线。
 * preserveAspectRatio=none 让曲线吃掉容器宽度，stroke 用 non-scaling-stroke 保持 2px。 */
function sparkSvg(series) {
  const points = series.points || [];
  if (points.length < 2) return '';

  const W = 300;
  const H = 64;
  const PAD = 6;
  const t0 = points[0].t;
  const t1 = points[points.length - 1].t;
  const span = t1 - t0 || 1;

  let lo = Math.min(...points.map(p => p.v));
  let hi = Math.max(...points.map(p => p.v));
  if (hi - lo < 1e-9) {
    hi += 0.5;
    lo -= 0.5;      // 完全平坦的曲线也要落在中间，不能贴边
  }

  const xOf = t => PAD + ((t - t0) / span) * (W - PAD * 2);
  const yOf = v => PAD + (1 - (v - lo) / (hi - lo)) * (H - PAD * 2);

  const line = points.map((p, i) => `${i ? 'L' : 'M'}${xOf(p.t).toFixed(1)} ${yOf(p.v).toFixed(1)}`).join(' ');
  const area = `${line} L${xOf(t1).toFixed(1)} ${H - PAD} L${xOf(t0).toFixed(1)} ${H - PAD} Z`;
  const last = points[points.length - 1];

  return `<svg class="spark" viewBox="0 0 ${W} ${H}" preserveAspectRatio="none" aria-hidden="true">
    <path class="spark-grid" d="M0 ${H / 2} H${W}"/>
    <path class="spark-area" d="${area}"/>
    <path class="spark-line" d="${line}" vector-effect="non-scaling-stroke"/>
    <circle class="spark-dot" cx="${xOf(last.t).toFixed(1)}" cy="${yOf(last.v).toFixed(1)}" r="2.4"/>
  </svg>`;
}

// ------------------------------------------------------------------ 场景

function scenesHtml() {
  if (!state.scenes.length) {
    return emptyHtml('没有场景', '在米家 App 里创建手动场景后，这里会自动出现');
  }

  return `<div class="list">
    ${state.scenes.map(s => `
      <div class="list-row">
        <div class="scene-icon">${ICON.scenes}</div>
        <div class="grow">
          <h3>${esc(s.name || '(未命名场景)')}
            <span class="chip ${s.local ? 'ok' : ''}">${s.local ? '可本地执行' : '仅云端'}</span>
          </h3>
          <p class="mono">${esc(s.id)}${s.homeId ? ' · 家庭 ' + esc(s.homeId) : ''}</p>
        </div>
        <button class="btn small primary" data-act="run-scene" data-id="${esc(s.id)}">
          ${ICON.play.replace('<svg', '<svg style="width:12px;height:12px"')} 执行
        </button>
      </div>`).join('')}
  </div>
  <div class="muted" style="margin-top:14px;font-size:12px">
    本地执行依赖中枢网关已经保存该场景的动作组；网关不可用时会自动回退到云端。
  </div>`;
}

// ------------------------------------------------------------------ 自动化

function rulesHtml() {
  return `<div class="section-title" style="margin-top:0">
      <h2>规则</h2>
      <div style="display:flex;gap:8px;align-items:center">
        <span class="hint">属性变化或定时触发，动作按顺序执行</span>
        <button class="btn primary small" data-act="rule-new">${ICON.plus} 新建规则</button>
      </div>
    </div>
    ${state.rules.length === 0
      ? emptyHtml('还没有自动化规则', '比如：门磁打开时点亮玄关灯，或每天 23:00 关闭所有灯')
      : `<div class="list">${state.rules.map(ruleCardHtml).join('')}</div>`}`;
}

function ruleCardHtml(rule) {
  const trigger = rule.triggerType === 'schedule'
    ? `定时 ${esc(rule.time || '--:--')}${rule.days && rule.days.length ? ' · ' + rule.days.map(d => '日一二三四五六'[d]).join('') : ' · 每天'}`
    : rule.triggerType === 'manual'
      ? '仅手动触发'
      : `当 ${esc(rule.deviceName || rule.did || '设备')} 的 ${esc(rule.property || '')} ${esc(OP_LABELS[rule.operator] || rule.operator)} ${esc(formatRaw(rule.value))}`;

  const actions = (rule.actions || []).map(a => {
    if (a.type === 'set') return `<div class="line"><span class="tag then">执行</span>${esc(a.deviceName || a.did)} · ${esc(a.property)} = ${esc(formatRaw(a.value))}</div>`;
    if (a.type === 'scene') return `<div class="line"><span class="tag then">场景</span>${esc(a.sceneName || a.sceneId)}</div>`;
    if (a.type === 'delay') return `<div class="line"><span class="tag">等待</span>${a.delayMs} ms</div>`;
    if (a.type === 'notify') {
      const text = typeof a.value === 'string' && a.value ? a.value : '命中摘要';
      return `<div class="line"><span class="tag then">通知</span>${esc(text)}</div>`;
    }
    return `<div class="line"><span class="tag">未知</span>${esc(a.type)}</div>`;
  }).join('') || '<div class="line muted">没有动作</div>';

  return `<div class="card rule-card">
    <div class="head">
      <h3>${esc(rule.name)}</h3>
      ${rule.enabled ? '<span class="chip ok">已启用</span>' : '<span class="chip">已停用</span>'}
      <button class="switch ${rule.enabled ? 'on' : ''}" style="margin-left:auto" data-act="rule-toggle" data-id="${esc(rule.id)}" data-next="${rule.enabled ? 0 : 1}"><span></span></button>
    </div>
    <div class="flow">
      <div class="line"><span class="tag when">触发</span>${trigger}</div>
      ${actions}
    </div>
    <div class="foot">
      <span>${rule.lastRunAt ? '上次 ' + timeText(rule.lastRunAt) + ' · ' + esc(rule.lastResult || '') : '尚未执行'}</span>
      <div style="margin-left:auto;display:flex;gap:6px">
        <button class="btn small ghost" data-act="rule-run" data-id="${esc(rule.id)}">运行一次</button>
        <button class="btn small ghost" data-act="rule-edit" data-id="${esc(rule.id)}">${ICON.edit}</button>
        <button class="btn small ghost danger" data-act="rule-delete" data-id="${esc(rule.id)}">${ICON.trash}</button>
      </div>
    </div>
  </div>`;
}

function formatRaw(value) {
  if (value === null || value === undefined) return '—';
  if (typeof value === 'boolean') return value ? '开' : '关';
  if (typeof value === 'object') return JSON.stringify(value);
  return fmtNumber(value);
}

// ------------------------------------------------------------------ 规则编辑器

function newRuleDraft() {
  const firstDevice = state.devices[0];
  return {
    id: null,
    name: '',
    enabled: true,
    triggerType: 'property',
    did: firstDevice ? firstDevice.did : '',
    property: '',
    operator: 'eq',
    value: 'true',
    time: '23:00',
    days: [],
    cooldownSeconds: 5,
    actions: [{ type: 'set', did: firstDevice ? firstDevice.did : '', property: '', value: '', sceneId: '' }],
  };
}

function draftFromRule(rule) {
  return {
    id: rule.id,
    name: rule.name,
    enabled: rule.enabled,
    triggerType: rule.triggerType,
    did: rule.did || '',
    property: rule.property || '',
    operator: rule.operator || 'eq',
    value: rule.value === null || rule.value === undefined ? '' : String(rule.value),
    time: rule.time || '23:00',
    days: rule.days || [],
    cooldownSeconds: rule.cooldownSeconds || 5,
    actions: (rule.actions || []).map(a => ({
      type: a.type,
      did: a.did || '',
      property: a.property || '',
      value: a.value === null || a.value === undefined ? '' : String(a.value),
      sceneId: a.sceneId || '',
      delayMs: a.delayMs || 0,
    })),
  };
}

async function openRuleEditor(rule) {
  ruleDraft = rule ? draftFromRule(rule) : newRuleDraft();
  if (ruleDraft.did) await ensurePanel(ruleDraft.did);

  // 补齐空属性，避免出现「选了设备却没有属性」的规则
  if (ruleDraft.triggerType === 'property' && !ruleDraft.property) {
    const first = propsOf(ruleDraft.did, false)[0];
    if (first) {
      ruleDraft.property = first.name;
      if (!ruleDraft.value) ruleDraft.value = defaultValueFor(ruleDraft.did, first.name, false);
    }
  }

  for (const action of ruleDraft.actions) {
    if (action.type === 'set' && action.did) {
      await ensurePanel(action.did);
      if (!action.property) {
        const first = propsOf(action.did, true)[0];
        if (first) {
          action.property = first.name;
          if (!action.value) action.value = defaultValueFor(action.did, first.name, true);
        }
      }
    }
  }

  renderRuleEditor();
}

async function ensurePanel(did) {
  if (!did || state.panelCache[did]) return state.panelCache[did];
  try {
    const panel = await api(`/api/devices/${encodeURIComponent(did)}`);
    state.panelCache[did] = panel;
    return panel;
  } catch {
    return null;
  }
}

function propsOf(did, writableOnly) {
  const panel = state.panelCache[did];
  if (!panel) return [];
  const list = [];
  for (const service of panel.services) {
    for (const p of service.properties) {
      if (writableOnly && !p.writable) continue;
      list.push(p);
    }
  }
  return list;
}

function propMeta(did, name) {
  return propsOf(did, false).find(p => p.name === name) || null;
}

// 新建规则时给一个能直接保存的默认值，省得用户面对空下拉框
function defaultValueFor(did, name, writableOnly) {
  const meta = propsOf(did, !!writableOnly).find(p => p.name === name);
  if (!meta) return '';
  if (meta.kind === 'switch') return 'true';
  if (meta.kind === 'enum' && meta.options && meta.options.length) return String(meta.options[0].value);
  if (meta.kind === 'range' || meta.kind === 'number') {
    const current = typeof meta.value === 'number' ? meta.value : meta.min ?? 0;
    return String(current);
  }
  return meta.value === null || meta.value === undefined ? '' : String(meta.value);
}

function deviceOptions(selected) {
  return state.devices
    .map(d => `<option value="${esc(d.did)}" ${d.did === selected ? 'selected' : ''}>${esc(d.displayName)}${d.room ? ' · ' + esc(d.room) : ''}</option>`)
    .join('');
}

function propertyOptions(did, selected, writableOnly) {
  const props = propsOf(did, writableOnly);
  if (!props.length) return '<option value="">（该设备没有可用属性）</option>';
  return props.map(p => `<option value="${esc(p.name)}" ${p.name === selected ? 'selected' : ''}>${esc(p.label)} (${esc(p.name)})</option>`).join('');
}

function valueControl(did, propertyName, value, field, writableOnly) {
  const meta = propMeta(did, propertyName);
  const safeValue = value === null || value === undefined ? '' : String(value);

  if (meta && meta.kind === 'switch') {
    return `<select data-field="${field}">
      <option value="true" ${safeValue === 'true' ? 'selected' : ''}>开</option>
      <option value="false" ${safeValue === 'false' ? 'selected' : ''}>关</option>
    </select>`;
  }

  if (meta && meta.kind === 'enum' && meta.options) {
    return `<select data-field="${field}">
      ${meta.options.map(o => `<option value="${esc(o.value)}" ${String(o.value) === safeValue ? 'selected' : ''}>${esc(o.label)}</option>`).join('')}
    </select>`;
  }

  if (meta && (meta.kind === 'range' || meta.kind === 'number')) {
    const range = meta.kind === 'range' ? `min="${meta.min}" max="${meta.max}" step="${meta.step || 1}"` : '';
    return `<input type="number" ${range} data-field="${field}" value="${esc(safeValue)}">`;
  }

  return `<input type="text" data-field="${field}" value="${esc(safeValue)}" placeholder="值">`;
}

function renderRuleEditor() {
  const d = ruleDraft;
  const isEdit = Boolean(d.id);

  const triggerFields = d.triggerType === 'schedule'
    ? `<div class="field-row">
        <div class="field"><label>时间</label><input type="time" data-field="time" value="${esc(d.time || '23:00')}"></div>
        <div class="field"><label>重复</label>
          <div class="segmented" style="padding-top:4px">
            ${'日一二三四五六'.split('').map((label, i) => `<button type="button" class="${d.days.includes(i) ? 'on' : ''}" data-act="toggle-day" data-day="${i}">${label}</button>`).join('')}
          </div>
        </div>
      </div>
      <div class="muted" style="font-size:11.5px">不选星期表示每天执行。</div>`
    : d.triggerType === 'manual'
      ? `<div class="muted" style="font-size:12px">只在自动化页面点「运行一次」时执行。</div>`
      : `<div class="field"><label>设备</label><select data-field="did" data-act="rule-device">${deviceOptions(d.did)}</select></div>
        <div class="field-row">
          <div class="field"><label>属性</label><select data-field="property">${propertyOptions(d.did, d.property, false)}</select></div>
          <div class="field"><label>条件</label>
            <select data-field="operator">
              ${Object.entries(OP_LABELS).map(([k, v]) => `<option value="${k}" ${k === d.operator ? 'selected' : ''}>${v}</option>`).join('')}
            </select>
          </div>
        </div>
        <div class="field"><label>目标值</label>${valueControl(d.did, d.property, d.value, 'value', false)}</div>`;

  const actionRows = d.actions.map((action, index) => {
    let fields = '';
    if (action.type === 'set') {
      fields = `<select data-field="actions.${index}.did" data-act="action-device" data-index="${index}">${deviceOptions(action.did)}</select>
        <select data-field="actions.${index}.property">${propertyOptions(action.did, action.property, true)}</select>
        ${valueControl(action.did, action.property, action.value, `actions.${index}.value`, true)}`;
    } else if (action.type === 'scene') {
      const options = state.scenes.map(s => `<option value="${esc(s.id)}" ${s.id === action.sceneId ? 'selected' : ''}>${esc(s.name || s.id)}</option>`).join('');
      fields = `<select data-field="actions.${index}.sceneId"><option value="">选择场景…</option>${options}</select>`;
    } else if (action.type === 'delay') {
      fields = `<input type="number" min="0" step="100" data-field="actions.${index}.delayMs" value="${action.delayMs || 0}" placeholder="毫秒">`;
    } else {
      fields = `<input type="text" style="flex:1;min-width:220px" data-field="actions.${index}.value" value="${esc(typeof action.value === 'string' ? action.value : '')}" placeholder="可选：自定义文字，支持 {rule} {message} {reason}">`;
    }

    return `<div class="action-row">
      <select data-field="actions.${index}.type" data-act="action-type" data-index="${index}">
        <option value="set" ${action.type === 'set' ? 'selected' : ''}>写属性</option>
        <option value="scene" ${action.type === 'scene' ? 'selected' : ''}>执行场景</option>
        <option value="delay" ${action.type === 'delay' ? 'selected' : ''}>等待</option>
        <option value="notify" ${action.type === 'notify' ? 'selected' : ''}>发送通知</option>
      </select>
      <div style="display:flex;gap:8px;flex-wrap:wrap;align-items:center">${fields}</div>
      <button class="icon-btn" data-act="remove-action" data-index="${index}" title="删除">${ICON.trash}</button>
    </div>`;
  }).join('');

  modalHost.innerHTML = `<div class="modal-mask" data-act="modal-mask">
    <div class="modal">
      <div class="modal-head">
        <h2>${isEdit ? '编辑自动化' : '新建自动化'}</h2>
        <button class="icon-btn" data-act="close-modal">${ICON.close}</button>
      </div>
      <div class="modal-body">
        <div class="form-grid">
          <div class="field"><label>规则名称</label><input type="text" data-field="name" value="${esc(d.name)}" placeholder="例如：回家自动开灯"></div>
          <div class="field-row">
            <div class="field"><label>触发方式</label>
              <select data-field="triggerType" data-act="trigger-type">
                <option value="property" ${d.triggerType === 'property' ? 'selected' : ''}>属性满足条件</option>
                <option value="schedule" ${d.triggerType === 'schedule' ? 'selected' : ''}>每天定时</option>
                <option value="manual" ${d.triggerType === 'manual' ? 'selected' : ''}>仅手动</option>
              </select>
            </div>
            <div class="field"><label>冷却时间（秒）</label><input type="number" min="1" data-field="cooldownSeconds" value="${d.cooldownSeconds}"></div>
          </div>
          ${triggerFields}
          <div class="field">
            <label>执行动作（按顺序）</label>
            <div style="display:flex;flex-direction:column;gap:8px">${actionRows}</div>
            <button class="btn small ghost" style="align-self:flex-start;margin-top:4px" data-act="add-action">${ICON.plus} 添加动作</button>
          </div>
        </div>
      </div>
      <div class="modal-foot">
        <button class="btn" data-act="close-modal">取消</button>
        <button class="btn primary" data-act="save-rule">保存</button>
      </div>
    </div>
  </div>`;
}

function setDraftField(field, value) {
  if (!ruleDraft) return;
  const parts = field.split('.');
  if (parts.length === 1) {
    ruleDraft[field] = value;
    return;
  }
  if (parts[0] === 'actions' && parts.length === 3) {
    const index = Number(parts[1]);
    if (ruleDraft.actions[index]) ruleDraft.actions[index][parts[2]] = value;
  }
}

async function saveRule() {
  if (!ruleDraft) return;
  if (!ruleDraft.name.trim()) {
    toast('请填写规则名称', 'error');
    return;
  }

  const payload = {
    id: ruleDraft.id || undefined,
    name: ruleDraft.name.trim(),
    enabled: ruleDraft.enabled,
    triggerType: ruleDraft.triggerType,
    did: ruleDraft.triggerType === 'property' ? ruleDraft.did : null,
    property: ruleDraft.triggerType === 'property' ? ruleDraft.property : null,
    operator: ruleDraft.operator,
    value: ruleDraft.triggerType === 'property' ? coerce(ruleDraft.did, ruleDraft.property, ruleDraft.value) : null,
    time: ruleDraft.triggerType === 'schedule' ? ruleDraft.time : null,
    days: ruleDraft.triggerType === 'schedule' ? ruleDraft.days : null,
    cooldownSeconds: Number(ruleDraft.cooldownSeconds) || 5,
    actions: ruleDraft.actions.map(a => ({
      type: a.type,
      did: a.type === 'set' ? a.did : null,
      property: a.type === 'set' ? a.property : null,
      value: a.type === 'set'
        ? coerce(a.did, a.property, a.value)
        : a.type === 'notify' && a.value
          ? String(a.value)
          : null,
      sceneId: a.type === 'scene' ? a.sceneId : null,
      delayMs: a.type === 'delay' ? Number(a.delayMs) || 0 : 0,
    })),
  };

  try {
    if (ruleDraft.id) await api(`/api/rules/${ruleDraft.id}`, { method: 'PUT', body: payload });
    else await api('/api/rules', { method: 'POST', body: payload });
    closeModal();
    state.rules = await api('/api/rules');
    render();
    toast('规则已保存', 'ok');
  } catch (err) {
    toast(err.message, 'error');
  }
}

function coerce(did, propertyName, raw) {
  const meta = propMeta(did, propertyName);
  if (!meta) return raw;
  if (meta.kind === 'switch') return String(raw) === 'true' || raw === true;
  if (meta.kind === 'enum') {
    const opt = (meta.options || []).find(o => String(o.value) === String(raw));
    return opt ? opt.value : raw;
  }
  if (meta.kind === 'number' || meta.kind === 'range' || meta.kind === 'color') {
    const n = Number(raw);
    return Number.isNaN(n) ? raw : n;
  }
  return raw;
}

function closeModal() {
  modalHost.innerHTML = '';
  ruleDraft = null;
}

// ------------------------------------------------------------------ 设置

function settingsHtml() {
  const s = state.session || {};
  const d = state.diagnostics;

  return `<div class="settings-grid">
    <div class="card panel-block">
      <h2>访问控制</h2>
      <p class="desc">
        只监听 127.0.0.1 时不要求令牌；监听 0.0.0.0 或局域网地址时自动启用。
        浏览器保存的是令牌的散列（HttpOnly Cookie），关掉浏览器再开仍然有效。
      </p>
      <div class="kv">
        <div class="line"><span class="k">令牌校验</span><span class="v">${state.auth && state.auth.required ? '已启用' : '未启用（仅本机）'}</span></div>
        <div class="line"><span class="k">当前浏览器</span><span class="v">${state.auth && state.auth.required ? '已通过' : '—'}</span></div>
      </div>
      <div class="actions-row">
        ${state.auth && state.auth.required
          ? '<button class="btn small danger" data-act="access-logout">退出访问（清除本机 Cookie）</button>'
          : '<span class="muted" style="font-size:12px">用 --listen 0.0.0.0 启动时会自动启用</span>'}
      </div>
    </div>

    <div class="card panel-block">
      <h2>账号</h2>
      <p class="desc">凭据保存在本机，由核心库自动续期；退出会删除凭据文件。</p>
      <div class="kv">
        <div class="line"><span class="k">状态</span><span class="v">${s.demo ? '演示模式' : s.loggedIn ? '已登录' : '未登录'}</span></div>
        <div class="line"><span class="k">用户 ID</span><span class="v mono">${esc(s.userId || '—')}</span></div>
        <div class="line"><span class="k">凭据文件</span><span class="v mono">${esc(s.authFile || '—')}</span></div>
        <div class="line"><span class="k">数据目录</span><span class="v mono">${esc(s.dataDirectory || '—')}</span></div>
      </div>
      <div class="actions-row">
        <button class="btn small" data-act="reload">重新加载设备</button>
        <button class="btn small danger" data-act="logout">退出登录</button>
      </div>
    </div>

    <div class="card panel-block">
      <h2>通道与诊断</h2>
      <p class="desc">平台按「中枢网关 → 局域网 → 米家云」的优先级选路，前一条走不通会自动降级。</p>
      ${d ? `<div class="kv">
        <div class="line"><span class="k">云端凭据</span><span class="v">${d.cloudReady ? '可用' : '未配置'} · ${d.tokenValid ? '令牌有效' : '令牌待验证'}</span></div>
        <div class="line"><span class="k">设备</span><span class="v">${d.deviceCount} 台 · 局域网可直连 ${d.lanDevices} 台</span></div>
        <div class="line"><span class="k">中枢网关</span><span class="v">${d.centralConfigured ? '证书已配置' + (d.certificateValidity ? ` · 剩余 ${String(d.certificateValidity).split('.')[0]}` : '') : esc(d.centralError || '未配置')}</span></div>
        <div class="line"><span class="k">通道</span><span class="v">${(d.channels || []).map(c => `<span class="chip">${esc(c)}</span>`).join(' ') || '—'}</span></div>
        <div class="line"><span class="k">规格缓存</span><span class="v">${d.specCachedFiles} 个文件 · <span class="mono">${esc(d.specCacheDirectory)}</span></span></div>
      </div>` : '<div class="muted">正在读取…</div>'}
      <div class="actions-row">
        <button class="btn small" data-act="diagnostics">重新自检</button>
        <button class="btn small" data-act="discover">发现局域网设备</button>
      </div>
      ${state.discover ? `<div style="margin-top:14px">
        ${state.discover.length === 0 ? '<div class="muted" style="font-size:12px">没有发现设备（需要与设备在同一局域网）</div>' : `
        <table class="table"><thead><tr><th>地址</th><th>型号</th><th>名称</th><th>状态</th></tr></thead><tbody>
          ${state.discover.map(x => `<tr><td class="mono">${esc(x.address)}:${x.port}</td><td>${esc(x.model || '—')}</td><td>${esc(x.name || '—')}</td><td>${x.bound ? '<span class="chip">已绑定</span>' : '<span class="chip ok">可直连</span>'}</td></tr>`).join('')}
        </tbody></table>`}
      </div>` : ''}
    </div>

    <div class="card panel-block" style="grid-column:1/-1">
      <h2>命中通知</h2>
      <p class="desc">
        规则里加了「发送通知」动作后，命中就把结果推到群机器人；企业微信与钉钉都是「添加机器人 → 复制 Webhook 地址」。
        相同内容在最小间隔内只发一次，避免属性抖动刷屏。
      </p>
      ${notificationInnerHtml()}
    </div>

    <div class="card panel-block" style="grid-column:1/-1">
      <h2>设备自定义</h2>
      <p class="desc">给设备起一个更顺手的名字、归到房间并决定是否出现在概览页。修改只影响本平台。</p>
      ${settingsDeviceTable()}
    </div>

    <div class="card panel-block" style="grid-column:1/-1">
      <h2>关于</h2>
      <p class="desc">
        米家设备管理平台（MiHome.NET）。设备面板由 MIoT-Spec 自动生成，不针对型号写死；
        云端 MQTT 推送需要先执行 <span class="mono">mihome login --oauth</span>，
        中枢网关本地控制需要 <span class="mono">mihome central cert</span>。
      </p>
      <div class="kv">
        <div class="line"><span class="k">版本</span><span class="v mono">${esc((d && d.platformVersion) || '0.1.0')}</span></div>
        <div class="line"><span class="k">接口</span><span class="v mono">/api/overview · /api/devices · /api/scenes · /api/rules · /api/events/stream</span></div>
      </div>
    </div>
  </div>`;
}

function settingsDeviceTable() {
  if (!state.devices.length) return '<div class="muted">还没有设备。</div>';

  const rooms = [...new Set(state.devices.map(d => d.room).filter(Boolean))];

  return `<table class="table">
    <thead><tr><th style="width:26%">设备</th><th style="width:24%">显示名称</th><th style="width:20%">房间</th><th style="width:10%">收藏</th><th style="width:10%">隐藏</th><th></th></tr></thead>
    <tbody>
      ${state.devices.map(d => `<tr>
        <td><div style="display:flex;align-items:center;gap:8px">${deviceIcon(d.category)}<div><div>${esc(d.name)}</div><div class="muted mono" style="font-size:10.5px">${esc(d.model)}</div></div></div></td>
        <td><input type="text" value="${esc(d.displayName)}" data-act="custom" data-did="${esc(d.did)}" data-field="alias" placeholder="${esc(d.name)}"></td>
        <td><input type="text" value="${esc(d.room || '')}" list="roomList" data-act="custom" data-did="${esc(d.did)}" data-field="room" placeholder="未分组"></td>
        <td><input type="checkbox" ${d.favorite ? 'checked' : ''} data-act="custom" data-did="${esc(d.did)}" data-field="favorite"></td>
        <td><input type="checkbox" ${d.hidden ? 'checked' : ''} data-act="custom" data-did="${esc(d.did)}" data-field="hidden"></td>
        <td>${d.online ? '<span class="chip ok">在线</span>' : '<span class="chip">离线</span>'}</td>
      </tr>`).join('')}
    </tbody>
  </table>
  <datalist id="roomList">${rooms.map(r => `<option value="${esc(r)}">`).join('')}</datalist>`;
}

async function loadDiagnostics() {
  try {
    state.diagnostics = await api('/api/diagnostics');
    if (state.view === 'settings') {
      viewEl.innerHTML = settingsHtml();
    }
  } catch (err) {
    if (state.view === 'settings') toast(err.message, 'error');
  }
}

function notificationInnerHtml() {
  const n = state.notify;
  if (!n) return '<div class="muted">正在读取…</div>';

  const recent = (n.recent || []).slice(0, 5);
  const last = n.lastSentAt ? stampText(Date.parse(n.lastSentAt), true) : '—';

  return `<div class="notify-form">
    <label class="notify-enable"><input type="checkbox" id="notifyEnabled" ${n.enabled ? 'checked' : ''}> 启用通知</label>
    <div class="field"><label>Webhook 地址</label>
      <input type="text" id="notifyUrl" value="${esc(n.url || '')}" placeholder="https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=…" autocomplete="off"></div>
    <div class="field-row">
      <div class="field"><label>格式</label>
        <select id="notifyFormat">
          <option value="wecom" ${n.format === 'wecom' ? 'selected' : ''}>企业微信群机器人</option>
          <option value="dingtalk" ${n.format === 'dingtalk' ? 'selected' : ''}>钉钉群机器人</option>
          <option value="generic" ${n.format === 'generic' ? 'selected' : ''}>自定义 JSON</option>
        </select>
      </div>
      <div class="field"><label>触发时机</label>
        <select id="notifyOn">
          <option value="always" ${n.notifyOn === 'always' ? 'selected' : ''}>每次命中</option>
          <option value="failure" ${n.notifyOn === 'failure' ? 'selected' : ''}>仅执行失败</option>
        </select>
      </div>
    </div>
    <div class="field-row">
      <div class="field"><label>最小间隔（秒）</label><input type="number" id="notifyInterval" min="0" max="3600" value="${n.minIntervalSeconds}"></div>
      <div class="field"><label>超时（秒）</label><input type="number" id="notifyTimeout" min="2" max="30" value="${n.timeoutSeconds}"></div>
    </div>
    <div class="actions-row">
      <button class="btn small primary" data-act="notify-save">保存</button>
      <button class="btn small" data-act="notify-test">发送测试</button>
      <span class="muted" style="font-size:12px">已发送 ${n.sentCount} · 失败 ${n.failedCount} · 忽略 ${n.skippedCount} · 最近 ${esc(last)}</span>
    </div>
    ${n.lastError ? `<div class="notify-error">最近错误：${esc(n.lastError)}</div>` : ''}
    ${recent.length ? `<div class="kv">${recent.map(r => `<div class="line"><span class="k mono">${esc(stampText(Date.parse(r.at), true))}</span><span class="v">${esc(r.message)}</span></div>`).join('')}</div>` : ''}
  </div>`;
}

async function loadNotifications() {
  try {
    state.notify = await api('/api/notifications');
    if (state.view === 'settings') {
      viewEl.innerHTML = settingsHtml();
    }
  } catch (err) {
    if (state.view === 'settings') toast(err.message, 'error');
  }
}

async function saveNotifications() {
  const payload = {
    enabled: $('#notifyEnabled').checked,
    url: $('#notifyUrl').value.trim(),
    format: $('#notifyFormat').value,
    notifyOn: $('#notifyOn').value,
    minIntervalSeconds: Number($('#notifyInterval').value) || 0,
    timeoutSeconds: Number($('#notifyTimeout').value) || 5,
  };

  try {
    state.notify = await api('/api/notifications', { method: 'PUT', body: payload });
    render();
    toast('通知设置已保存', 'ok');
  } catch (err) {
    toast(err.message, 'error');
  }
}

async function testNotification(el) {
  el.disabled = true;
  try {
    const res = await api('/api/notifications/test', { method: 'POST', body: {} });
    toast(res.status === 'sent' ? '测试消息已发送，去群里看看' : `没有发出：${res.message}`, res.ok ? 'ok' : 'error');
    state.notify = await api('/api/notifications');
    if (state.view === 'settings') render();
  } catch (err) {
    toast(err.message, 'error');
  } finally {
    el.disabled = false;
  }
}

// ------------------------------------------------------------------ 事件

function connectEvents() {
  if (state.eventSource) return;
  const es = new EventSource('/api/events/stream');
  state.eventSource = es;

  es.onopen = () => setLive(true);
  es.onerror = () => setLive(false);
  es.onmessage = (event) => {
    let data;
    try { data = JSON.parse(event.data); } catch { return; }
    handleEvent(data);
  };
}

function setLive(on) {
  liveEl.className = `live ${on ? 'on' : 'off'}`;
  liveEl.querySelector('span').textContent = on ? '实时连接' : '连接中断';
}

function handleEvent(ev) {
  state.events.unshift(ev);
  if (state.events.length > 200) state.events.pop();

  if (ev.kind === 'PropertyChanged' && ev.did) {
    updateCardFromEvent(ev);
    updatePanelFromEvent(ev);
  }

  if (ev.kind === 'Online' || ev.kind === 'Offline') {
    const d = findDevice(ev.did);
    if (d) {
      d.online = ev.kind === 'Online';
      if (state.view === 'devices' || state.view === 'overview') render();
    }
  }

  if (state.view === 'overview') {
    const timeline = $('#timeline');
    if (timeline) timeline.innerHTML = timelineHtml();
  }

  if (ev.kind === 'Rule' && state.view === 'automation') {
    api('/api/rules').then(rules => { state.rules = rules; render(); }).catch(() => {});
  }
}

function updateCardFromEvent(ev) {
  const card = document.querySelector(`.device-card[data-did="${CSS.escape(ev.did)}"]`);
  if (!card) return;
  const d = findDevice(ev.did);
  if (!d) return;

  if (d.primaryProperty && ev.property === d.primaryProperty) {
    d.primaryValue = ev.value;
    const sw = card.querySelector('.switch');
    if (sw) {
      sw.classList.toggle('on', ev.value === true);
      sw.dataset.next = ev.value === true ? '0' : '1';
    }
  }

  if (ev.property) {
    d.headline = null; // 让位给新值提示
    const foot = card.querySelector('.headline');
    if (foot && d.primaryProperty !== ev.property) {
      foot.textContent = `${ev.label || ev.property} ${fmtValue(null, ev.value)}`;
    }
  }
}

function updatePanelFromEvent(ev) {
  const panel = state.panel;
  if (!panel || panel.did !== ev.did) return;

  let target = null;
  for (const service of panel.services) {
    for (const prop of service.properties) {
      if (prop.siid === ev.siid && prop.piid === ev.piid) target = prop;
    }
  }
  if (!target) return;
  target.value = ev.value;

  const holder = drawerEl.querySelector(`.prop[data-pk="${ev.siid}.${ev.piid}"]`);
  if (!holder) return;

  if (target.kind === 'switch') {
    const sw = holder.querySelector('.switch');
    if (sw) sw.classList.toggle('on', ev.value === true);
    const text = holder.querySelector('.readonly-value');
    if (text) text.textContent = ev.value === true ? '已开启' : ev.value === false ? '已关闭' : '—';
  } else if (target.kind === 'range') {
    const range = holder.querySelector('input[type=range]');
    if (range && typeof ev.value === 'number') range.value = ev.value;
    const out = holder.querySelector('output');
    if (out) out.textContent = fmtValue(target, ev.value);
  } else if (target.kind === 'enum') {
    const buttons = holder.querySelectorAll('.segmented button');
    (target.options || []).forEach((o, i) => {
      if (buttons[i]) buttons[i].classList.toggle('on', String(o.value) === String(ev.value));
    });
  } else {
    const text = holder.querySelector('.readonly-value');
    if (text) text.textContent = fmtValue(target, ev.value);
  }

  const chip = panel.sensors && panel.sensors.find(s => s.siid === ev.siid && s.piid === ev.piid);
  if (chip) chip.value = ev.value;
}

// ------------------------------------------------------------------ 交互

document.addEventListener('click', async (event) => {
  const el = event.target.closest('[data-act]');
  if (!el) return;
  const act = el.dataset.act;

  if (act === 'nav') {
    setView(el.dataset.view);
    return;
  }

  if (act === 'open') {
    if (event.target.closest('[data-act="toggle"]')) return;
    openPanel(el.dataset.did);
    return;
  }

  if (act === 'close-drawer') {
    drawerEl.classList.add('hidden');
    state.panel = null;
    state.panelDid = null;
    state.editing = false;
    return;
  }

  if (act === 'start-qr') return startQrLogin();

  if (act === 'token-login') return submitToken();

  if (act === 'access-logout') {
    try {
      await api('/api/auth/logout', { method: 'POST' });
    } catch (err) {
      toast(err.message, 'error');
      return;
    }
    state.session = null;
    await boot();
    return;
  }

  if (act === 'recheck') {
    await boot();
    return;
  }

  if (act === 'reload') {
    await loadAll();
    return;
  }

  if (act === 'filter') {
    state.room = el.dataset.room;
    render();
    return;
  }

  if (act === 'refresh-values') {
    el.disabled = true;
    try {
      const values = await api('/api/devices/values', {
        method: 'POST',
        body: { dids: state.devices.filter(d => d.online).map(d => d.did) },
      });
      state.devices = await api('/api/devices');
      for (const d of state.devices) {
        const bucket = values[d.did];
        if (bucket && d.primaryProperty) {
          d.primaryValue = bucket[d.primaryProperty] ?? d.primaryValue;
        }
      }
      render();
      toast('已刷新设备状态', 'ok');
    } catch (err) {
      toast(err.message, 'error');
    } finally {
      el.disabled = false;
    }
    return;
  }

  if (act === 'toggle') {
    event.stopPropagation();
    const did = el.dataset.did;
    const next = el.dataset.next === '1';
    el.classList.toggle('on', next);
    el.dataset.next = next ? '0' : '1';
    try {
      await api(`/api/devices/${encodeURIComponent(did)}/properties`, {
        method: 'POST',
        body: { siid: Number(el.dataset.siid), piid: Number(el.dataset.piid), value: next },
      });
      const d = findDevice(did);
      if (d) d.primaryValue = next;
    } catch (err) {
      el.classList.toggle('on', !next);
      el.dataset.next = next ? '1' : '0';
      toast(err.message, 'error');
    }
    return;
  }

  if (act === 'set') {
    const did = state.panel && state.panel.did;
    if (!did) return;
    const siid = Number(el.dataset.siid);
    const piid = Number(el.dataset.piid);
    const kind = el.dataset.kind;
    let value;

    if (kind === 'switch') {
      value = el.dataset.next === '1';
      el.classList.toggle('on', value);
      el.dataset.next = value ? '0' : '1';
      const text = el.parentElement.querySelector('.readonly-value');
      if (text) text.textContent = value ? '已开启' : '已关闭';
    } else if (kind === 'enum') {
      const prop = currentProp(siid, piid);
      const index = Number(el.dataset.idx);
      value = prop && prop.options ? prop.options[index].value : null;
      el.parentElement.querySelectorAll('button').forEach(b => b.classList.remove('on'));
      el.classList.add('on');
    } else {
      return;
    }

    try {
      await api(`/api/devices/${encodeURIComponent(did)}/properties`, {
        method: 'POST',
        body: { siid, piid, value },
      });
      const prop = currentProp(siid, piid);
      if (prop) prop.value = value;
    } catch (err) {
      toast(err.message, 'error');
      if (state.panel) openPanel(did);
    }
    return;
  }

  if (act === 'run-action') {
    const did = state.panel && state.panel.did;
    if (!did) return;
    el.disabled = true;
    try {
      const res = await api(`/api/devices/${encodeURIComponent(did)}/actions`, {
        method: 'POST',
        body: { siid: Number(el.dataset.siid), aiid: Number(el.dataset.aiid), arguments: [] },
      });
      toast(res.message || `已执行 ${el.dataset.name}`, res.ok ? 'ok' : 'error');
    } catch (err) {
      toast(err.message, 'error');
    } finally {
      el.disabled = false;
    }
    return;
  }

  if (act === 'favorite') {
    const panel = state.panel;
    if (!panel) return;
    try {
      await api(`/api/customizations/${encodeURIComponent(panel.did)}`, {
        method: 'PUT',
        body: { favorite: !panel.favorite },
      });
      panel.favorite = !panel.favorite;
      const d = findDevice(panel.did);
      if (d) d.favorite = panel.favorite;
      renderPanel();
    } catch (err) {
      toast(err.message, 'error');
    }
    return;
  }

  if (act === 'edit-device') {
    state.editing = !state.editing;
    renderPanel();
    if (state.editing) {
      const save = document.createElement('button');
      save.className = 'btn small primary';
      save.textContent = '保存';
      save.dataset.act = 'save-device';
      drawerEl.querySelector('.drawer-foot').appendChild(save);
    }
    return;
  }

  if (act === 'save-device') {
    const panel = state.panel;
    if (!panel) return;
    const alias = $('#edAlias') ? $('#edAlias').value.trim() : '';
    const room = $('#edRoom') ? $('#edRoom').value.trim() : '';
    try {
      await api(`/api/customizations/${encodeURIComponent(panel.did)}`, {
        method: 'PUT',
        body: { alias, room },
      });
      panel.displayName = alias || panel.name;
      panel.room = room || null;
      state.editing = false;
      const d = findDevice(panel.did);
      if (d) {
        d.displayName = panel.displayName;
        d.room = panel.room;
      }
      renderPanel();
      render();
      toast('已保存', 'ok');
    } catch (err) {
      toast(err.message, 'error');
    }
    return;
  }

  if (act === 'refresh-panel') {
    if (state.panelDid) openPanel(state.panelDid);
    return;
  }

  if (act === 'history-range') {
    const hours = Number(el.dataset.hours) || 24;
    state.historyHours = hours;
    if (state.panelDid) await loadHistory(state.panelDid, hours);
    return;
  }

  if (act === 'notify-save') {
    await saveNotifications();
    return;
  }

  if (act === 'notify-test') {
    await testNotification(el);
    return;
  }

  if (act === 'run-scene') {
    const id = el.dataset.id;
    el.disabled = true;
    try {
      const res = await api(`/api/scenes/${encodeURIComponent(id)}/run`, { method: 'POST', body: { preferLocal: true } });
      toast(res.success ? `${res.message}${res.channel ? ' · ' + channelLabel(res.channel) : ''}` : res.message, res.success ? 'ok' : 'error');
    } catch (err) {
      toast(err.message, 'error');
    } finally {
      el.disabled = false;
    }
    return;
  }

  if (act === 'rule-new') {
    await openRuleEditor(null);
    return;
  }

  if (act === 'rule-edit') {
    const rule = state.rules.find(r => r.id === el.dataset.id);
    if (rule) await openRuleEditor(rule);
    return;
  }

  if (act === 'rule-delete') {
    if (!confirm('删除这条规则？')) return;
    try {
      await api(`/api/rules/${el.dataset.id}`, { method: 'DELETE' });
      state.rules = await api('/api/rules');
      render();
      toast('规则已删除', 'ok');
    } catch (err) {
      toast(err.message, 'error');
    }
    return;
  }

  if (act === 'rule-toggle') {
    const next = el.dataset.next === '1';
    try {
      await api(`/api/rules/${el.dataset.id}/toggle`, { method: 'POST', body: { enabled: next } });
      state.rules = await api('/api/rules');
      render();
    } catch (err) {
      toast(err.message, 'error');
    }
    return;
  }

  if (act === 'rule-run') {
    el.disabled = true;
    try {
      const res = await api(`/api/rules/${el.dataset.id}/run`, { method: 'POST', body: {} });
      toast(res.success ? `已执行：${res.message}` : `执行失败：${res.message}`, res.success ? 'ok' : 'error');
      state.rules = await api('/api/rules');
      if (state.view === 'automation') render();
    } catch (err) {
      toast(err.message, 'error');
    } finally {
      el.disabled = false;
    }
    return;
  }

  if (act === 'close-modal') {
    closeModal();
    return;
  }

  if (act === 'modal-mask') {
    if (event.target === el) closeModal();
    return;
  }

  if (act === 'add-action') {
    const did = ruleDraft.did || (state.devices[0] && state.devices[0].did) || '';
    const first = propsOf(did, true)[0];
    ruleDraft.actions.push({
      type: 'set',
      did,
      property: first ? first.name : '',
      value: first ? defaultValueFor(did, first.name, true) : '',
    });
    renderRuleEditor();
    return;
  }

  if (act === 'remove-action') {
    ruleDraft.actions.splice(Number(el.dataset.index), 1);
    renderRuleEditor();
    return;
  }

  if (act === 'toggle-day') {
    const day = Number(el.dataset.day);
    ruleDraft.days = ruleDraft.days.includes(day) ? ruleDraft.days.filter(d => d !== day) : [...ruleDraft.days, day];
    renderRuleEditor();
    return;
  }

  if (act === 'save-rule') {
    await saveRule();
    return;
  }

  if (act === 'logout') {
    if (!confirm('退出登录并删除本机凭据？')) return;
    await api('/api/session/logout', { method: 'POST' });
    location.reload();
    return;
  }

  if (act === 'diagnostics') {
    await loadDiagnostics();
    toast('已重新自检', 'ok');
    return;
  }

  if (act === 'discover') {
    el.disabled = true;
    toast('正在搜索局域网…');
    try {
      state.discover = await api('/api/discover?seconds=4');
      viewEl.innerHTML = settingsHtml();
      toast(`发现 ${state.discover.length} 台设备`, 'ok');
    } catch (err) {
      toast(err.message, 'error');
    } finally {
      el.disabled = false;
    }
    return;
  }
});

// 表单交互：输入即时写回草稿；结构性变化重新渲染
document.addEventListener('input', (event) => {
  const el = event.target;

  // 滑块拖动时只更新读数，松手（change）才下发指令，避免刷接口
  if (el.type === 'range' && el.dataset.act === 'set') {
    const prop = currentProp(Number(el.dataset.siid), Number(el.dataset.piid));
    const output = el.parentElement.querySelector('output');
    if (prop && output) output.textContent = fmtValue(prop, Number(el.value));
    return;
  }

  if (!el.dataset || !el.dataset.field) return;
  if (el.dataset.act === 'custom') return; // 自定义表格在 change 时提交

  if (ruleDraft) setDraftField(el.dataset.field, el.value);
});

document.addEventListener('change', async (event) => {
  const el = event.target;

  if (el.dataset && el.dataset.act === 'custom') {
    const did = el.dataset.did;
    const field = el.dataset.field;
    const body = {};
    body[field] = field === 'favorite' || field === 'hidden' ? el.checked : el.value.trim();

    try {
      await api(`/api/customizations/${encodeURIComponent(did)}`, { method: 'PUT', body });
      const d = findDevice(did);
      if (d) {
        if (field === 'alias') d.displayName = el.value.trim() || d.name;
        if (field === 'room') d.room = el.value.trim() || null;
        if (field === 'favorite') d.favorite = el.checked;
        if (field === 'hidden') d.hidden = el.checked;
      }
      renderNav();
    } catch (err) {
      toast(err.message, 'error');
    }
    return;
  }

  if (el.dataset && el.dataset.field && ruleDraft) {
    setDraftField(el.dataset.field, el.value);
  }

  if (el.dataset && el.dataset.act === 'action-type') {
    const index = Number(el.dataset.index);
    ruleDraft.actions[index] = { type: el.value, did: ruleDraft.actions[index].did || (state.devices[0] && state.devices[0].did) || '', property: '', value: '', sceneId: '', delayMs: 0 };
    if (el.value === 'set' && ruleDraft.actions[index].did) await ensurePanel(ruleDraft.actions[index].did);
    renderRuleEditor();
    return;
  }

  if (el.dataset && el.dataset.act === 'action-device') {
    const index = Number(el.dataset.index);
    await ensurePanel(el.value);
    const first = propsOf(el.value, true)[0];
    ruleDraft.actions[index].did = el.value;
    ruleDraft.actions[index].property = first ? first.name : '';
    ruleDraft.actions[index].value = first ? defaultValueFor(el.value, first.name, true) : '';
    renderRuleEditor();
    return;
  }

  if (el.dataset && el.dataset.act === 'rule-device') {
    await ensurePanel(el.value);
    const first = propsOf(el.value, false)[0];
    ruleDraft.did = el.value;
    ruleDraft.property = first ? first.name : '';
    ruleDraft.value = first ? defaultValueFor(el.value, first.name, false) : '';
    renderRuleEditor();
    return;
  }

  if (el.dataset && el.dataset.act === 'trigger-type') {
    ruleDraft.triggerType = el.value;
    renderRuleEditor();
    return;
  }

  if (el.dataset && el.dataset.field && ruleDraft && el.tagName === 'SELECT' && el.dataset.field === 'property') {
    const meta = propMeta(ruleDraft.did, el.value);
    if (meta) {
      ruleDraft.property = el.value;
      ruleDraft.value = meta.kind === 'switch' ? 'true' : meta.kind === 'enum' && meta.options && meta.options[0] ? String(meta.options[0].value) : '';
      renderRuleEditor();
    }
    return;
  }

  if (el.type === 'range' && el.dataset.act === 'set') {
    const did = state.panel && state.panel.did;
    if (!did) return;
    try {
      await api(`/api/devices/${encodeURIComponent(did)}/properties`, {
        method: 'POST',
        body: { siid: Number(el.dataset.siid), piid: Number(el.dataset.piid), value: Number(el.value) },
      });
      const prop = currentProp(Number(el.dataset.siid), Number(el.dataset.piid));
      if (prop) prop.value = Number(el.value);
    } catch (err) {
      toast(err.message, 'error');
    }
    return;
  }

  if ((el.type === 'color' || el.type === 'number' || el.type === 'text') && el.dataset.act === 'set') {
    const did = state.panel && state.panel.did;
    if (!did) return;
    let value = el.value;
    if (el.type === 'color') value = parseInt(el.value.slice(1), 16);
    if (el.type === 'number') value = Number(el.value);

    try {
      await api(`/api/devices/${encodeURIComponent(did)}/properties`, {
        method: 'POST',
        body: { siid: Number(el.dataset.siid), piid: Number(el.dataset.piid), value },
      });
      const prop = currentProp(Number(el.dataset.siid), Number(el.dataset.piid));
      if (prop) prop.value = value;
      const hex = el.parentElement.querySelector('.mono');
      if (hex && el.type === 'color') hex.textContent = el.value.toUpperCase();
    } catch (err) {
      toast(err.message, 'error');
    }
  }
});

function currentProp(siid, piid) {
  const panel = state.panel;
  if (!panel) return null;
  for (const service of panel.services) {
    for (const prop of service.properties) {
      if (prop.siid === siid && prop.piid === piid) return prop;
    }
  }
  return null;
}

// 搜索框
$('#search').addEventListener('input', (event) => {
  state.search = event.target.value;
  if (state.view === 'devices') viewEl.innerHTML = devicesHtml();
});

$('#refreshBtn').addEventListener('click', async () => {
  try {
    await api('/api/session/refresh', { method: 'POST' });
    await loadAll();
    toast('已重新加载', 'ok');
  } catch (err) {
    toast(err.message, 'error');
  }
});

window.addEventListener('keydown', (event) => {
  if (event.key === 'Escape') {
    if (modalHost.innerHTML) closeModal();
    else if (!drawerEl.classList.contains('hidden')) {
      drawerEl.classList.add('hidden');
      state.panel = null;
    }
  }
});

boot();
