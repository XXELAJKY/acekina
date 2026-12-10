// PatientFlow Čakáreň – lokálna konzola. Používa rovnaké API ako centrála.
'use strict';
const $ = (id) => document.getElementById(id);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const fmtTime = (t) => t ? new Date(t).toLocaleString('sk-SK') : '–';
let settings = null, media = [];

async function api(path, opts = {}) {
  const key = localStorage.getItem('pfApiKey');
  opts.headers = Object.assign({}, opts.headers || {}, key ? { 'X-Api-Key': key } : {});
  if (opts.json !== undefined) { opts.body = JSON.stringify(opts.json); opts.headers['Content-Type'] = 'application/json'; }
  const r = await fetch('/api/v1' + path, opts);
  if (r.status === 401) { askKey(); throw new Error('Chýba API kľúč.'); }
  const ct = r.headers.get('content-type') || '';
  const body = ct.includes('json') ? await r.json() : null;
  if (!r.ok) throw new Error(body?.error || (body?.errors || []).join(' ') || ('HTTP ' + r.status));
  return body;
}

function askKey() {
  if ($('keyBar')) return;
  const bar = document.createElement('div');
  bar.id = 'keyBar'; bar.className = 'card';
  bar.innerHTML = 'Konzola je otvorená z iného PC. Zadajte API kľúč: <input id="keyIn" size="50"> <button class="btn" id="keyOk">OK</button>';
  document.querySelector('main').prepend(bar);
  $('keyOk').onclick = () => { localStorage.setItem('pfApiKey', $('keyIn').value.trim()); location.reload(); };
}

// ---- záložky ----
document.querySelectorAll('#tabs button').forEach(b => b.onclick = () => {
  document.querySelectorAll('#tabs button').forEach(x => x.classList.toggle('active', x === b));
  document.querySelectorAll('main section').forEach(s => s.classList.toggle('active', s.id === b.dataset.tab));
  refresh();
});
const activeTab = () => document.querySelector('#tabs button.active').dataset.tab;

// ---- stav ----
async function loadStatus() {
  const s = await api('/status');
  $('site').textContent = `${s.site} · ${s.machine} · v${s.version}`;
  $('health').innerHTML = s.healthy ? '<span class="ok">● V poriadku</span>' : '<span class="bad">● Problém</span>';
  $('svc').innerHTML = `
    <dt>Beží od</dt><dd>${fmtTime(s.startedAt)}</dd>
    <dt>Pamäť</dt><dd>${s.memoryMb} MB</dd>
    <dt>Volania dnes</dt><dd>${s.callsToday}</dd>
    <dt>Posledné</dt><dd>${s.lastCall ? esc(s.lastCall.patientNo) + ' → ' + esc(s.lastCall.doorLabel) + ', ' + fmtTime(s.lastCall.receivedAt) : '–'}</dd>
    <dt>Centrála</dt><dd>${s.heartbeat.url ? (s.heartbeat.error ? '<span class="bad">' + esc(s.heartbeat.error) + '</span>' : '<span class="ok">OK ' + fmtTime(s.heartbeat.lastOk) + '</span>') : 'nenastavená'}</dd>`;
  $('nis').innerHTML = `
    <dt>Adresár</dt><dd>${esc(s.nis.dir)}</dd>
    <dt>Stav</dt><dd>${s.nis.ok ? '<span class="ok">dostupný</span>' : '<span class="bad">' + esc(s.nis.error || 'nedostupný') + '</span>'}</dd>
    <dt>Kontrola</dt><dd>${fmtTime(s.nis.lastPoll)}</dd>
    <dt>Spracované</dt><dd>${s.nis.filesProcessed} (chybné ${s.nis.filesFailed})</dd>
    <dt>Kópie pre ACekarnu</dt><dd>${esc(s.nis.forwardDir || 'vypnuté')}</dd>`;
  $('displaysBody').innerHTML = s.displays.map(d => `<tr>
    <td>${esc(d.name)} <span class="small">(${esc(d.id)})</span></td><td>${esc(d.mode)}</td>
    <td>${d.playerOnline ? '<span class="ok">online</span>' : '<span class="bad">offline</span>'} <span class="small">${esc(d.currentItem || '')}</span></td>
    <td class="big">${esc(d.current || '')}</td><td>${d.queued}</td>
    <td><button class="btn secondary" data-restart="${esc(d.id)}">Reštart prehrávača</button>
        <a class="small" href="/player.html?preview=1&display=${encodeURIComponent(d.id)}" target="_blank">otvoriť v prehliadači</a></td></tr>`).join('');
  document.querySelectorAll('[data-restart]').forEach(b => b.onclick = () => api('/player/restart?display=' + encodeURIComponent(b.dataset.restart), { method: 'POST' }));
  $('errorsCard').hidden = s.errors.length === 0;
  $('errors').innerHTML = s.errors.map(e => `<li>${esc(e)}</li>`).join('');
}

$('testBtn').onclick = async () => {
  try {
    const c = await api('/calls', { method: 'POST', json: { patientNo: $('testNo').value, doorId: $('testDoor').value } });
    $('testMsg').textContent = `Vyvolané číslo ${c.patientNo} na obrazovke ${c.displayId}.`;
    loadStatus();
  } catch (e) { $('testMsg').textContent = e.message; }
};

// ---- volania ----
async function loadCalls() {
  const calls = await api('/calls?limit=200');
  $('callsBody').innerHTML = calls.map(c => `<tr><td>${fmtTime(c.receivedAt)}</td><td><b>${esc(c.patientNo)}</b></td><td>${esc(c.doorLabel)}</td><td>${esc(c.displayId)}</td><td>${esc(c.source)}</td></tr>`).join('');
}

// ---- médiá ----
async function loadMedia() {
  const list = await api('/media');
  media = list.map(x => Object.assign(x.media, { slides: x.slides }));
  if (!settings) settings = await api('/settings');
  const usage = (id) => settings.displays.flatMap(d => [
    d.loopMediaId === id ? `slučka ${d.name}` : null,
    d.callTemplateMediaId === id ? `vyvolanie ${d.name}` : null,
    d.playlist.some(p => p.mediaId === id) ? `playlist ${d.name}` : null]).filter(Boolean).join(', ');
  $('mediaBody').innerHTML = media.map(m => `<tr>
    <td><b>${esc(m.name)}</b><div class="small">${esc(m.fileName)} · ${(m.sizeBytes / 1024 / 1024).toFixed(1)} MB${m.placeholders ? ' · ' + esc(m.placeholders) : ''}</div>
        ${m.error ? '<div class="small warn">' + esc(m.error) + '</div>' : ''}</td>
    <td>${esc(m.kind)}${m.status === 'converting' ? ' <span class="small">(prevod…)</span>' : ''}</td>
    <td>${m.version}</td><td>${esc(m.validFrom || '')} – ${esc(m.validTo || '')}</td>
    <td class="thumbs">${m.kind === 'image' ? `<img src="/api/v1/media/${m.id}/file">` : ''}${m.slides && m.kind === 'presentation' ? Array.from({ length: Math.min(m.slides, 4) }, (_, i) => `<img src="/api/v1/media/${m.id}/slides/slide-${String(i + 1).padStart(3, '0')}.png">`).join('') : ''}</td>
    <td class="small">${esc(usage(m.id))}</td>
    <td><button class="btn danger" data-del="${m.id}">Zmazať</button></td></tr>`).join('');
  document.querySelectorAll('[data-del]').forEach(b => b.onclick = async () => {
    await api('/media/' + b.dataset.del, { method: 'DELETE' }); settings = null; loadMedia();
  });
}

async function upload(files) {
  for (const f of files) {
    const fd = new FormData();
    fd.append('file', f);
    if ($('validFrom').value) fd.append('validFrom', $('validFrom').value);
    if ($('validTo').value) fd.append('validTo', $('validTo').value);
    $('uploadMsg').textContent = `Nahrávam ${f.name}…`;
    try { await api('/media', { method: 'POST', body: fd }); $('uploadMsg').textContent = `${f.name} nahraté.`; }
    catch (e) { $('uploadMsg').innerHTML = `<span class="bad">${esc(f.name)}: ${esc(e.message)}</span>`; }
  }
  loadMedia();
}
$('file').onchange = (e) => upload(e.target.files);
const drop = $('drop');
drop.ondragover = (e) => { e.preventDefault(); drop.classList.add('over'); };
drop.ondragleave = () => drop.classList.remove('over');
drop.ondrop = (e) => { e.preventDefault(); drop.classList.remove('over'); upload(e.dataTransfer.files); };

// ---- obrazovky a dvere ----
async function loadDisplays() {
  settings = await api('/settings');
  if (!media.length) { const list = await api('/media'); media = list.map(x => Object.assign(x.media, { slides: x.slides })); }
  renderDisplays();
}

function mediaOptions(sel, kinds) {
  return '<option value="">– žiadne –</option>' + media.filter(m => kinds.includes(m.kind))
    .map(m => `<option value="${m.id}" ${m.id === sel ? 'selected' : ''}>${esc(m.name)} (v${m.version})</option>`).join('');
}

function renderDisplays() {
  const s = settings;
  $('displayCards').innerHTML = s.displays.map((d, i) => `<div class="card"><h2>Obrazovka ${esc(d.name)}</h2>
    <div class="row">
      <label class="f"><span>Id</span><input data-d="${i}" data-k="id" value="${esc(d.id)}" size="8"></label>
      <label class="f"><span>Názov</span><input data-d="${i}" data-k="name" value="${esc(d.name)}"></label>
      <label class="f"><span>Monitor (0 = prvý)</span><input type="number" data-d="${i}" data-k="monitorIndex" value="${d.monitorIndex}"></label>
      <label class="f"><span>Režim</span><select data-d="${i}" data-k="mode">${['Playlist', 'PowerPoint', 'LibreOffice'].map(m => `<option ${d.mode === m ? 'selected' : ''}>${m}</option>`).join('')}</select></label>
      <label class="f"><span>Gong</span><select data-d="${i}" data-k="gong"><option value="true" ${d.gong ? 'selected' : ''}>áno</option><option value="false" ${!d.gong ? 'selected' : ''}>nie</option></select></label>
    </div>
    <div class="row">
      <label class="f"><span>Slučka oznamov (Presentace1) – režim PowerPoint/LibreOffice</span><select data-d="${i}" data-k="loopMediaId">${mediaOptions(d.loopMediaId, ['presentation'])}</select></label>
      <label class="f"><span>Šablóna vyvolania (Presentace2)</span><select data-d="${i}" data-k="callTemplateMediaId">${mediaOptions(d.callTemplateMediaId, ['presentation'])}</select></label>
    </div>
    <h2>Playlist</h2>
    <table><tbody>${d.playlist.map((p, j) => {
      const m = media.find(x => x.id === p.mediaId);
      return `<tr><td>${j + 1}.</td><td>${esc(m ? m.name : p.mediaId)} <span class="small">${esc(m?.kind || '')}</span></td>
        <td><input type="number" min="0" data-pl="${i}:${j}" value="${p.durationS}"> s</td>
        <td><button class="btn secondary" data-up="${i}:${j}">↑</button> <button class="btn danger" data-rm="${i}:${j}">✕</button></td></tr>`;
    }).join('')}</tbody></table>
    <div class="row" style="margin-top:8px"><select id="addPl${i}">${mediaOptions(null, ['image', 'video', 'presentation'])}</select>
      <button class="btn secondary" data-addpl="${i}">Pridať do playlistu</button>
      ${s.displays.length > 1 ? `<button class="btn danger" data-rmdisp="${i}">Odstrániť obrazovku</button>` : ''}</div>
  </div>`).join('');

  $('doorsBody').innerHTML = s.doors.map((d, i) => `<tr>
    <td><input data-door="${i}" data-k="id" value="${esc(d.id)}" size="6"></td>
    <td><input data-door="${i}" data-k="label" value="${esc(d.label)}"></td>
    <td><select data-door="${i}" data-k="displayId">${s.displays.map(x => `<option value="${esc(x.id)}" ${x.id === d.displayId ? 'selected' : ''}>${esc(x.name)}</option>`).join('')}</select></td>
    <td><button class="btn danger" data-rmdoor="${i}">✕</button></td></tr>`).join('');
  $('testDoor').innerHTML = s.doors.map(d => `<option value="${esc(d.id)}">${esc(d.label)}</option>`).join('');

  document.querySelectorAll('[data-d]').forEach(el => el.onchange = () => {
    const d = s.displays[+el.dataset.d]; let v = el.value;
    if (el.dataset.k === 'monitorIndex') v = +v;
    if (el.dataset.k === 'gong') v = v === 'true';
    if (v === '' && el.dataset.k.endsWith('MediaId')) v = null;
    d[el.dataset.k] = v;
  });
  document.querySelectorAll('[data-door]').forEach(el => el.onchange = () => { s.doors[+el.dataset.door][el.dataset.k] = el.value; });
  document.querySelectorAll('[data-pl]').forEach(el => el.onchange = () => { const [i, j] = el.dataset.pl.split(':'); s.displays[i].playlist[j].durationS = +el.value; });
  document.querySelectorAll('[data-rm]').forEach(el => el.onclick = () => { const [i, j] = el.dataset.rm.split(':'); s.displays[i].playlist.splice(j, 1); renderDisplays(); });
  document.querySelectorAll('[data-up]').forEach(el => el.onclick = () => { const [i, j] = el.dataset.up.split(':').map(Number); if (j > 0) { const pl = s.displays[i].playlist; [pl[j - 1], pl[j]] = [pl[j], pl[j - 1]]; renderDisplays(); } });
  document.querySelectorAll('[data-addpl]').forEach(el => el.onclick = () => { const i = +el.dataset.addpl; const id = $('addPl' + i).value; if (id) { s.displays[i].playlist.push({ mediaId: id, durationS: 10 }); renderDisplays(); } });
  document.querySelectorAll('[data-rmdoor]').forEach(el => el.onclick = () => { s.doors.splice(+el.dataset.rmdoor, 1); renderDisplays(); });
  document.querySelectorAll('[data-rmdisp]').forEach(el => el.onclick = () => { s.displays.splice(+el.dataset.rmdisp, 1); renderDisplays(); });
}
$('addDoor').onclick = () => { const n = settings.doors.length + 1; settings.doors.push({ id: String(n), label: String(n), displayId: settings.displays[0].id }); renderDisplays(); };
$('addDisplay').onclick = () => { const n = settings.displays.length + 1; settings.displays.push({ id: 'tv' + n, name: 'TV ' + n, monitorIndex: n - 1, mode: 'Playlist', gong: true, playlist: [], loopMediaId: null, callTemplateMediaId: null }); renderDisplays(); };
$('saveDisplays').onclick = async () => {
  try { await api('/settings', { method: 'PUT', json: settings }); $('displaysMsg').innerHTML = '<span class="ok">Uložené, prehrávače sa prepnú pri najbližšej snímke.</span>'; }
  catch (e) { $('displaysMsg').innerHTML = `<span class="bad">${esc(e.message)}</span>`; }
};

// ---- nastavenia ----
const fields = ['watchDir', 'extension', 'pollIntervalS', 'callDisplayS', 'infoRows', 'expiryS', 'retentionDays', 'forwardDir', 'siteName', 'consolePort', 'allowRemote', 'apiKey', 'centralUrl', 'heartbeatIntervalS'];
async function loadSettings() {
  settings = await api('/settings');
  for (const f of fields) $('s_' + f).value = settings[f] ?? '';
}
$('genKey').onclick = () => { const a = new Uint8Array(24); crypto.getRandomValues(a); $('s_apiKey').value = Array.from(a, b => b.toString(16).padStart(2, '0')).join(''); };
$('saveSettings').onclick = async () => {
  const s = Object.assign({}, settings);
  for (const f of fields) {
    const el = $('s_' + f); let v = el.value;
    if (el.type === 'number') v = +v;
    if (f === 'allowRemote') v = v === 'true';
    if ((f === 'forwardDir' || f === 'centralUrl') && !v) v = null;
    s[f] = v;
  }
  try {
    const r = await api('/settings', { method: 'PUT', json: s });
    settings = s;
    $('settingsMsg').innerHTML = '<span class="ok">Uložené.</span>' + (r.restartRequired ? ' <span class="warn">Zmena portu alebo vzdialeného prístupu platí po reštarte služby.</span>' : '');
  } catch (e) { $('settingsMsg').innerHTML = `<span class="bad">${esc(e.message)}</span>`; }
};

// ---- udalosti ----
async function loadLog() {
  const ev = await api('/log?limit=200');
  $('logBody').innerHTML = ev.map(e => `<tr><td>${fmtTime(e.time)}</td><td>${esc(e.component)}</td><td class="${e.level === 'error' ? 'bad' : e.level === 'warning' ? 'warn' : ''}">${esc(e.level)}</td><td>${esc(e.message)}</td></tr>`).join('');
}

async function refresh() {
  try {
    const t = activeTab();
    if (t === 'stav') { await loadStatus(); if (!settings) { settings = await api('/settings'); renderDisplays(); } }
    if (t === 'volania') await loadCalls();
    if (t === 'media') await loadMedia();
    if (t === 'obrazovky') await loadDisplays();
    if (t === 'nastavenia') await loadSettings();
    if (t === 'log') await loadLog();
  } catch (e) { console.warn(e); }
}

// živé obnovenie stavu pri vyvolaní
try {
  const key = localStorage.getItem('pfApiKey');
  const es = new EventSource('/api/v1/events' + (key ? '?key=' + encodeURIComponent(key) : ''));
  es.addEventListener('call', () => { if (['stav', 'volania'].includes(activeTab())) refresh(); });
  es.addEventListener('media', () => { if (activeTab() === 'media') refresh(); });
} catch (e) { /* bez živých udalostí */ }
setInterval(() => { if (activeTab() === 'stav') refresh(); }, 5000);
refresh();
