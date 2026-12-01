// 접속 모드 선택(원격 제어 / 모니터링 / 파일 탐색만) 및 파일 삭제 UI 검증.
'use strict';

const fs = require('fs');
const path = require('path');
const vm = require('vm');
const assert = require('assert');

const root = path.join(__dirname, '..');
const html = fs.readFileSync(path.join(root, 'web', 'viewer.html'), 'utf8');
const js = fs.readFileSync(path.join(root, 'web', 'viewer.js'), 'utf8');

function createHarness() {
  const ids = new Set();
  for (const m of html.matchAll(/\bid=["']([^"']+)["']/g)) ids.add(m[1]);
  const listeners = new Map();
  const elems = new Map();

  function makeEl(id) {
    const el = {
      id, _cls: new Set(), style: {}, dataset: {}, hidden: false, value: '', checked: false,
      textContent: '', innerHTML: '', children: [], firstChild: { style: {} },
      classList: {
        add: c => el._cls.add(c),
        remove: c => el._cls.delete(c),
        contains: c => el._cls.has(c),
        toggle: (c, v) => (v === undefined ? (el._cls.has(c) ? el._cls.delete(c) : el._cls.add(c)) : (v ? el._cls.add(c) : el._cls.delete(c)))
      },
      addEventListener: (ev, fn) => {
        if (!listeners.has(id)) listeners.set(id, new Map());
        const m = listeners.get(id);
        if (!m.has(ev)) m.set(ev, []);
        m.get(ev).push(fn);
      },
      removeEventListener: () => {},
      appendChild: c => { el.children.push(c); return c; },
      querySelector: () => makeEl('_q'),
      querySelectorAll: () => [],
      getBoundingClientRect: () => ({ left: 0, top: 0, width: 1000, height: 600 }),
      getContext: () => ({ fillStyle: '', fillRect() {}, drawImage() {}, clearRect() {} }),
      focus() {}, select() {}, click() {},
      clientWidth: 1000, clientHeight: 600, naturalWidth: 32, width: 1000, height: 600, files: [], options: []
    };
    return el;
  }

  for (const id of ids) elems.set(id, makeEl(id));
  const body = makeEl('body');

  const wsCreated = [];
  const wsSent = [];
  const xhrs = [];

  class FakeWS {
    constructor(url) { this.url = url; this.readyState = 1; wsCreated.push(this); }
    send(s) { wsSent.push(JSON.parse(s)); }
    close() { this.readyState = 3; }
  }

  class FakeXHR {
    constructor() { this.headers = {}; this.status = 200; this.responseText = '{}'; this.upload = {}; xhrs.push(this); }
    open(m, u) { this.method = m; this.url = u; }
    setRequestHeader(k, v) { this.headers[k] = v; }
    send(b) { this.body = b; }
  }

  const sandbox = {
    window: {
      addEventListener: (ev, fn) => {
        if (!listeners.has('window')) listeners.set('window', new Map());
        const m = listeners.get('window');
        if (!m.has(ev)) m.set(ev, []);
        m.get(ev).push(fn);
      },
      removeEventListener() {},
      matchMedia: () => ({ matches: false, addEventListener() {}, addListener() {} }),
      requestAnimationFrame: fn => { fn(); return 1; },
      innerWidth: 1280, innerHeight: 800
    },
    document: {
      body, documentElement: makeEl('html'), hidden: false,
      getElementById: id => elems.get(id) || null,
      querySelector: s => { const m = /^#([\w-]+)/.exec(s); return (m && elems.get(m[1])) || makeEl('_q'); },
      querySelectorAll: () => [],
      createElement: tag => makeEl('_new_' + tag),
      addEventListener: () => {}
    },
    navigator: { clipboard: null, serviceWorker: undefined, userAgent: 'node' },
    location: { protocol: 'http:', host: '127.0.0.1:5900', search: '', pathname: '/', href: 'http://127.0.0.1:5900/' },
    history: { replaceState() {} },
    localStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    performance: { now: () => 1000 },
    WebSocket: FakeWS, XMLHttpRequest: FakeXHR,
    Image: function () { return makeEl('_img'); },
    Blob: function () {}, URL: { createObjectURL: () => 'blob:x', revokeObjectURL() {} },
    JSON, Math, Date, parseInt, parseFloat, isNaN, encodeURIComponent, decodeURIComponent,
    setTimeout: () => 1, clearTimeout() {}, setInterval: () => 1, clearInterval() {},
    console, prompt: () => 'newdir', alert() {}, confirm: () => true
  };
  sandbox.globalThis = sandbox; sandbox.self = sandbox;
  sandbox.matchMedia = sandbox.window.matchMedia;
  sandbox.requestAnimationFrame = sandbox.window.requestAnimationFrame;

  vm.createContext(sandbox);
  new vm.Script(js, { filename: 'viewer.js' }).runInContext(sandbox);

  function fire(id, ev, payload) {
    const m = listeners.get(id);
    if (!m || !m.has(ev)) return;
    for (const fn of m.get(ev)) fn(Object.assign({ preventDefault() {}, stopPropagation() {}, target: elems.get(id) }, payload || {}));
  }

  return { sandbox, elems, body, wsCreated, wsSent, xhrs, fire };
}

let passed = 0;
function check(label, fn) {
  fn();
  passed++;
  console.log('PASS ' + label);
}

// 1) 시작 시 접속 방식 선택 창(#pick) 표시 (단일 PC 포함)
check('start shows connect mode selector even without bridge sub-PCs', () => {
  const h = createHarness();
  const peersReq = h.xhrs.find(x => x.url === '/peers');
  assert(peersReq, '/peers requested on start');
  peersReq.responseText = JSON.stringify({ self: 'MyPC', peers: [] });
  peersReq.onload();
  assert(h.elems.get('pick').classList.contains('on'), 'mode picker shown');
  assert.equal(h.wsCreated.length, 0, 'WebSocket not opened before user chooses mode');
});

// 2) 모니터링 모드 선택: /ws?mode=monitor 연결 + 마우스/키보드 입력 완전 차단 + 휠 로컬 줌
check('monitor mode connects with ?mode=monitor and blocks all remote input', () => {
  const h = createHarness();
  const peersReq = h.xhrs.find(x => x.url === '/peers');
  peersReq.responseText = JSON.stringify({ self: 'MyPC', peers: [] });
  peersReq.onload();

  h.fire('pickModeMonitor', 'click');
  assert.equal(h.wsCreated.length, 1);
  assert(h.wsCreated[0].url.endsWith('/ws?mode=monitor'), 'WS URL uses ?mode=monitor');
  assert(h.body.classList.contains('monitor-mode'), 'monitor-mode body class set');

  h.wsCreated[0].onopen();
  h.wsCreated[0].onmessage({ data: JSON.stringify({ t: 'init', w: 1920, h: 1080, cols: 15, rows: 9, screen: 0, screens: 1, scale: 100, way: 'GDI', sizes: [[1920, 1080]], sw: 1920, sh: 1080, flow: 1, view: 1, tile: 128 }) });
  h.wsSent.length = 0;

  // 마우스 이동/클릭/키보드/휠 시도 -> 원격 입력 메시지가 0건이어야 한다
  h.fire('screen', 'mousedown', { button: 0, clientX: 100, clientY: 100 });
  h.fire('screen', 'mousemove', { clientX: 150, clientY: 120 });
  h.fire('window', 'mouseup', { button: 0, clientX: 150, clientY: 120 });
  const scaleBefore = h.sandbox.scale;
  h.fire('screen', 'wheel', { deltaY: -100, clientX: 200, clientY: 200 });
  assert(h.sandbox.scale > scaleBefore, 'wheel performs local zoom in monitor mode');
  h.fire('window', 'keydown', { key: 'a', keyCode: 65 });
  h.fire('window', 'keyup', { key: 'a', keyCode: 65 });

  const inputTypes = h.wsSent.filter(m => ['move', 'btn', 'wheel', 'key', 'text', 'clipset', 'screen'].includes(m.t));
  assert.equal(inputTypes.length, 0, 'zero remote input sent in monitor mode');
});

// 3) 모니터링 ↔ 원격 제어 실시간 전환(#bMode)
check('bMode toggles monitor and control live over WebSocket', () => {
  const h = createHarness();
  const peersReq = h.xhrs.find(x => x.url === '/peers');
  peersReq.responseText = JSON.stringify({ self: 'MyPC', peers: [] });
  peersReq.onload();

  h.fire('pickModeMonitor', 'click');
  h.wsCreated[0].onopen();
  h.wsSent.length = 0;

  h.fire('bMode', 'click');
  assert(!h.body.classList.contains('monitor-mode'), 'switched to control mode');
  assert(h.wsSent.some(m => m.t === 'mode' && m.v === 'control'), 'sent mode=control');

  h.wsSent.length = 0;
  h.fire('bMode', 'click');
  assert(h.body.classList.contains('monitor-mode'), 'switched back to monitor mode');
  assert(h.wsSent.some(m => m.t === 'mode' && m.v === 'monitor'), 'sent mode=monitor');
});

// 4) 파일 탐색만 (화면 없음) 모드: WebSocket 미연결 + #files 바로 열림 + /fs/list 호출
check('files-only mode skips WebSocket and opens file explorer directly', () => {
  const h = createHarness();
  const peersReq = h.xhrs.find(x => x.url === '/peers');
  peersReq.responseText = JSON.stringify({ self: 'MyPC', peers: [] });
  peersReq.onload();

  h.fire('pickModeFiles', 'click');
  assert.equal(h.wsCreated.length, 0, 'no WebSocket opened in files-only mode');
  assert(h.body.classList.contains('files-only'), 'files-only body class active');
  assert(h.elems.get('files').classList.contains('on'), 'file explorer opened immediately');
  assert(h.xhrs.some(x => x.url.startsWith('/fs/list?')), '/fs/list called immediately');
});

// 5) 파일 삭제 버튼: POST /fs/delete + X-RC-Fs: 1 + paths JSON
check('file deletion sends authenticated POST /fs/delete with X-RC-Fs header', () => {
  const h = createHarness();
  h.sandbox.fsCur = 'C:\\Temp';
  h.sandbox.picked = [{ n: 'old.txt', p: 'C:\\Temp\\old.txt', d: false, s: 10 }];
  h.fire('fsDel', 'click');

  const delReq = h.xhrs.find(x => x.url === '/fs/delete');
  assert(delReq, 'POST /fs/delete sent');
  assert.equal(delReq.method, 'POST');
  assert.equal(delReq.headers['X-RC-Fs'], '1');
  assert.deepEqual(JSON.parse(delReq.body), { paths: ['C:\\Temp\\old.txt'] });
});

// 6) 녹화/캡처 툴바 버튼 클릭 시 ReferenceError 없이 동작 (toast 정의 확인)
check('record and capture buttons work without ReferenceError', () => {
  const h = createHarness();
  h.fire('bRec', 'click');
  h.fire('bCap', 'click');
  assert(h.xhrs.some(x => x.url === '/rec/start'), '/rec/start called');
  assert(h.xhrs.some(x => x.url === '/rec/capture'), '/rec/capture called');
});

console.log('ALL ' + passed + ' VIEWER MODES & FILE DELETE CHECKS PASSED');
