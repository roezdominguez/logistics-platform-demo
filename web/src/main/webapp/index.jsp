<%@ page contentType="text/html;charset=UTF-8" pageEncoding="UTF-8" import="dev.logiflow.web.Html" %>
<!DOCTYPE html>
<html lang="es">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <title>LogiFlow · Ingreso</title>
    <link rel="stylesheet" href="css/app.css">
</head>
<body class="login-page">
<main class="login-card">
    <h1 class="brand">Logi<span>Flow</span></h1>
    <p class="muted">Plataforma logística · demo</p>

    <% if (request.getAttribute("error") != null) { %>
        <div class="alert"><%= Html.escape(request.getAttribute("error")) %></div>
    <% } %>

    <form method="post" action="login" autocomplete="off">
        <label>Usuario
            <input name="username" required autofocus maxlength="50">
        </label>
        <label>Contraseña
            <input name="password" type="password" required maxlength="100">
        </label>
        <button type="submit">Ingresar</button>
    </form>

    <details class="demo-users">
        <summary>Usuarios de prueba</summary>
        <table>
            <tr><th>Usuario</th><th>Contraseña</th><th>Alcance</th></tr>
            <tr><td>admin</td><td>Admin#2026</td><td>Todos los depósitos, todos los permisos</td></tr>
            <tr><td>operador</td><td>Operador#2026</td><td>Depósito NORTE, sin sincronización manual</td></tr>
            <tr><td>consulta</td><td>Consulta#2026</td><td>Depósito SUR, solo lectura</td></tr>
        </table>
    </details>
</main>
</body>
</html>
