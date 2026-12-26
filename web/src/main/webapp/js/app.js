'use strict';

// Todo el texto que viene de la API se inserta con textContent: nunca se interpreta como HTML.
const csrf = document.querySelector('meta[name="csrf-token"]').content;
const user = JSON.parse(document.querySelector('meta[name="user"]').content || '{}');
const can = (perm) => (user.permissions || []).includes(perm);
const $ = (sel) => document.querySelector(sel);

async function api(path, options = {}) {
  const init = { method: options.method || 'GET', headers: { Accept: 'application/json' } };
  if (options.body !== undefined) {
    init.headers['Content-Type'] = 'application/json';
    init.headers['X-CSRF-Token'] = csrf;
    init.body = JSON.stringify(options.body);
  }
  const res = await fetch(`bff${path}`, init);
  const instance = res.headers.get('X-Instance');
  if (instance) $('#served-by').textContent = `Última respuesta atendida por la réplica ${instance}`;
  if (res.status === 401) { location.href = './'; throw new Error('Sesión vencida'); }
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data.error || data.title || `Error ${res.status}`);
  return data;
}

function el(tag, text, className) {
  const node = document.createElement(tag);
  if (text !== undefined && text !== null) node.textContent = String(text);
  if (className) node.className = className;
  return node;
}

function row(cells) {
  const tr = document.createElement('tr');
  cells.forEach((c) => tr.appendChild(c instanceof Node ? wrapTd(c) : el('td', c)));
  return tr;
}

function wrapTd(node) { const td = document.createElement('td'); td.appendChild(node); return td; }

function badge(status) { return el('span', status, `badge ${status.toLowerCase()}`); }

function fill(tbody, rows, emptyText) {
  tbody.replaceChildren(...(rows.length ? rows : [row([emptyText])]));
}

function toast(message, isError) {
  const t = el('div', message, `toast${isError ? ' error' : ''}`);
  document.body.appendChild(t);
  setTimeout(() => t.remove(), 4000);
}

const fmtDate = (v) => (v ? new Date(v).toLocaleString('es-AR', { timeZone: 'UTC' }) : '—');
const fmtDay = (v) => (v ? v.substring(0, 10) : '—');

// ---------- permisos y pestañas ----------
document.querySelectorAll('[data-perm]').forEach((n) => { if (!can(n.dataset.perm)) n.remove(); });
$('#who').textContent = `${user.displayName || user.username} · ${user.warehouse ? `depósito ${user.warehouse}` : 'todos los depósitos'}`;

let jobsTimer = null;
$('#tabs').addEventListener('click', (e) => {
  const tab = e.target.dataset.tab;
  if (!tab) return;
  document.querySelectorAll('#tabs button').forEach((b) => b.classList.toggle('active', b.dataset.tab === tab));
  document.querySelectorAll('.tab').forEach((s) => s.classList.toggle('active', s.id === tab));
  clearInterval(jobsTimer);
  if (tab === 'dashboard') loadDashboard();
  if (tab === 'shipments') loadShipments();
  if (tab === 'jobs') { loadJobs(); jobsTimer = setInterval(loadJobs, 2000); }
});

// ---------- panel ----------
async function loadDashboard() {
  try {
    const d = await api('/dashboard');
    const cards = d.byStatus.map((s) => card(s.status, s.count));
    cards.push(card('Atrasados', d.delayed, 'warn'));
    $('#status-cards').replaceChildren(...cards);
    fill($('#sync-runs'), d.recentSyncs.map((s) => row([s.trigger, fmtDate(s.startedAt), s.updated, s.created, s.error || '—'])), 'Sin sincronizaciones todavía');
  } catch (err) { toast(err.message, true); }
}

function card(label, value, extra) {
  const c = el('div', null, `card ${extra || ''}`);
  c.append(el('span', value, 'value'), el('span', label, 'label'));
  return c;
}

$('#sync-now')?.addEventListener('click', async () => {
  try {
    const r = await api('/sync', { method: 'POST', body: {} });
    toast(`Sincronización: ${r.updated} actualizados, ${r.created} nuevos`);
    loadDashboard();
  } catch (err) { toast(err.message, true); }
});

// ---------- envíos ----------
let page = 1;
async function loadShipments() {
  const form = new FormData($('#shipment-filter'));
  const params = new URLSearchParams({ page, pageSize: 15 });
  if (form.get('q')) params.set('q', form.get('q'));
  if (form.get('status')) params.set('status', form.get('status'));
  try {
    const p = await api(`/shipments?${params}`);
    fill($('#shipment-rows'), p.items.map((s) => {
      const link = el('a', s.trackingCode);
      link.href = '#';
      link.addEventListener('click', (e) => { e.preventDefault(); showShipment(s.trackingCode); });
      const promised = el('span', fmtDay(s.promisedDate), s.isDelayed ? 'late' : '');
      return row([link, s.customer, s.city, s.carrier, s.warehouse, badge(s.status), promised]);
    }), 'Sin resultados');
    const pages = Math.max(1, Math.ceil(p.total / p.pageSize));
    $('#page-info').textContent = `Página ${p.page} de ${pages} · ${p.total} envíos`;
    $('#prev').disabled = p.page <= 1;
    $('#next').disabled = p.page >= pages;
  } catch (err) { toast(err.message, true); }
}

$('#shipment-filter').addEventListener('submit', (e) => { e.preventDefault(); page = 1; loadShipments(); });
$('#prev').addEventListener('click', () => { page -= 1; loadShipments(); });
$('#next').addEventListener('click', () => { page += 1; loadShipments(); });

async function showShipment(code) {
  const box = $('#shipment-detail');
  try {
    const d = await api(`/shipments/${encodeURIComponent(code)}`);
    const list = el('ul');
    d.events.forEach((ev) => list.appendChild(el('li', `${fmtDate(ev.createdAt)} · ${ev.status} · ${ev.note || ''} (${ev.source})`)));
    const close = el('button', 'Cerrar', 'link');
    close.addEventListener('click', () => box.classList.add('hidden'));
    box.replaceChildren(el('h3', `${d.shipment.trackingCode} · ${d.shipment.customer}`), list, close);
    box.classList.remove('hidden');
  } catch (err) { toast(err.message, true); }
}

// ---------- trabajos ----------
if (can('jobs:write')) {
  api('/jobs/types').then((types) => {
    const select = $('#enqueue select');
    Object.entries(types).forEach(([value, label]) => {
      const opt = el('option', label);
      opt.value = value;
      select.appendChild(opt);
    });
  }).catch(() => {});

  $('#enqueue').addEventListener('submit', async (e) => {
    e.preventDefault();
    const form = new FormData(e.target);
    try {
      const r = await api('/jobs', { method: 'POST', body: { type: form.get('type'), count: Number(form.get('count')) } });
      toast(`${r.enqueued} trabajos encolados`);
      loadJobs();
    } catch (err) { toast(err.message, true); }
  });
}

async function loadJobs() {
  try {
    const s = await api('/jobs/stats');
    $('#job-cards').replaceChildren(...s.byStatus.map((x) => card(x.status, x.count)));
    const max = Math.max(1, ...s.byInstance.map((i) => i.completed + i.failed + i.processing));
    fill($('#instance-rows'), s.byInstance.map((i) => {
      const bar = el('div', null, 'bar');
      bar.style.width = `${Math.round(((i.completed + i.failed + i.processing) / max) * 100)}%`;
      return row([i.instance, i.completed, i.failed, i.processing, bar]);
    }), 'Ninguna réplica procesó trabajos todavía');
    fill($('#job-rows'), s.recent.map((j) => row([
      j.id, j.type, badge(j.status), j.attempts, j.workerId || j.processedBy || '—', j.result || j.errorMessage || '—',
    ])), 'Sin trabajos');
  } catch (err) { toast(err.message, true); }
}

// ---------- asistente ----------
let conversationId = null;

function addBubble(role, text, meta) {
  const b = el('div', null, `bubble ${role}`);
  b.appendChild(el('p', text));
  if (meta) b.appendChild(el('small', meta));
  $('#chat-log').appendChild(b);
  $('#chat-log').scrollTop = $('#chat-log').scrollHeight;
}

$('#chat-form')?.addEventListener('submit', async (e) => {
  e.preventDefault();
  const input = e.target.message;
  const message = input.value.trim();
  if (!message) return;
  input.value = '';
  addBubble('user', message);
  try {
    const r = await api('/ai/chat', { method: 'POST', body: { conversationId, message } });
    conversationId = r.conversationId;
    const tools = r.toolsUsed.length ? `herramientas: ${r.toolsUsed.join(', ')} · ` : '';
    addBubble('assistant', r.reply, `${tools}${r.model} · réplica ${r.instance}`);
  } catch (err) { addBubble('assistant error', err.message); }
});

$('#new-chat')?.addEventListener('click', () => { conversationId = null; $('#chat-log').replaceChildren(); });

loadDashboard();
