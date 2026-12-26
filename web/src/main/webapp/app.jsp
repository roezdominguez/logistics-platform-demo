<%@ page contentType="text/html;charset=UTF-8" pageEncoding="UTF-8" import="dev.logiflow.web.Html,dev.logiflow.web.Session" %>
<%
    String csrf = (String) session.getAttribute(Session.CSRF);
    String user = (String) session.getAttribute(Session.USER);
%>
<!DOCTYPE html>
<html lang="es">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <meta name="csrf-token" content="<%= Html.escape(csrf) %>">
    <meta name="user" content="<%= Html.escape(user) %>">
    <title>LogiFlow</title>
    <link rel="stylesheet" href="css/app.css">
    <script src="js/app.js" defer></script>
</head>
<body>
<header class="topbar">
    <h1 class="brand">Logi<span>Flow</span></h1>
    <nav id="tabs">
        <button data-tab="dashboard" class="active">Panel</button>
        <button data-tab="shipments">Envíos</button>
        <button data-tab="jobs" data-perm="jobs:read">Trabajos</button>
        <button data-tab="assistant" data-perm="ai:chat">Asistente IA</button>
    </nav>
    <div class="session">
        <span id="who"></span>
        <form method="post" action="logout">
            <input type="hidden" name="csrf" value="<%= Html.escape(csrf) %>">
            <button class="link">Salir</button>
        </form>
    </div>
</header>

<main>
    <section id="dashboard" class="tab active">
        <div class="section-head">
            <h2>Panel</h2>
            <button id="sync-now" data-perm="sync:run">Sincronizar ahora</button>
        </div>
        <div id="status-cards" class="cards"></div>
        <h3>Últimas sincronizaciones con el transportista</h3>
        <table class="grid"><thead><tr><th>Origen</th><th>Inicio (UTC)</th><th>Actualizados</th><th>Nuevos</th><th>Error</th></tr></thead>
            <tbody id="sync-runs"></tbody></table>
    </section>

    <section id="shipments" class="tab">
        <div class="section-head">
            <h2>Envíos</h2>
            <form id="shipment-filter" class="inline">
                <input name="q" placeholder="Código, cliente o ciudad">
                <select name="status">
                    <option value="">Todos los estados</option>
                    <option>CREATED</option><option>PICKED</option><option>IN_TRANSIT</option>
                    <option>DELIVERED</option><option>FAILED</option>
                </select>
                <button>Buscar</button>
            </form>
        </div>
        <table class="grid"><thead><tr><th>Código</th><th>Cliente</th><th>Ciudad</th><th>Transportista</th><th>Depósito</th><th>Estado</th><th>Prometido</th></tr></thead>
            <tbody id="shipment-rows"></tbody></table>
        <div class="pager"><button id="prev">‹</button><span id="page-info"></span><button id="next">›</button></div>
        <aside id="shipment-detail" class="detail hidden"></aside>
    </section>

    <section id="jobs" class="tab">
        <div class="section-head">
            <h2>Trabajos distribuidos</h2>
            <form id="enqueue" class="inline" data-perm="jobs:write">
                <select name="type"></select>
                <input name="count" type="number" min="1" max="200" value="30">
                <button>Encolar</button>
            </form>
        </div>
        <p class="muted">Cada réplica de la API toma trabajos de la cola con un claim atómico en SQL Server.
            Si una réplica cae, su lease vence y otra lo retoma. La tabla se actualiza sola.</p>
        <div id="job-cards" class="cards"></div>
        <h3>Carga por réplica</h3>
        <table class="grid"><thead><tr><th>Réplica</th><th>Completados</th><th>Fallidos</th><th>En curso</th><th></th></tr></thead>
            <tbody id="instance-rows"></tbody></table>
        <h3>Últimos trabajos</h3>
        <table class="grid"><thead><tr><th>#</th><th>Tipo</th><th>Estado</th><th>Intentos</th><th>Réplica</th><th>Resultado</th></tr></thead>
            <tbody id="job-rows"></tbody></table>
    </section>

    <section id="assistant" class="tab">
        <div class="section-head"><h2>Asistente IA</h2><button id="new-chat" class="link">Nueva conversación</button></div>
        <p class="muted">Probá: “¿cómo está el LF-000001?”, “¿qué envíos están atrasados?” o “dame un resumen”.</p>
        <div id="chat-log" class="chat"></div>
        <form id="chat-form" class="chat-input">
            <input name="message" maxlength="2000" placeholder="Escribí tu consulta" required>
            <button>Enviar</button>
        </form>
    </section>
</main>

<footer id="served-by" class="muted"></footer>
</body>
</html>
