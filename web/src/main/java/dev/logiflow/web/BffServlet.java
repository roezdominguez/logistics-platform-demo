package dev.logiflow.web;

import jakarta.servlet.annotation.WebServlet;
import jakarta.servlet.http.HttpServlet;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import jakarta.servlet.http.HttpSession;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.regex.Pattern;

/**
 * Backend-for-frontend: el JavaScript del navegador llama a /bff/*, y este servlet reenvía a /api/*
 * agregando el JWT guardado en la sesión. El navegador solo maneja una cookie de sesión HttpOnly.
 */
@WebServlet(name = "bff", urlPatterns = "/bff/*")
public class BffServlet extends HttpServlet {

    /** Solo se reenvían rutas conocidas; nada de rutas arbitrarias ni "..". */
    static final Pattern ALLOWED = Pattern.compile(
            "^/(dashboard|shipments(/[A-Za-z0-9-]{1,30})?|jobs(/(stats|types))?|ai/chat|ai/conversations/[0-9a-fA-F-]{36}|sync|auth/me)$");

    private static final int MAX_BODY_BYTES = 16 * 1024;

    @Override
    protected void service(HttpServletRequest req, HttpServletResponse resp) throws IOException {
        HttpSession session = req.getSession(false);
        String token = session == null ? null : (String) session.getAttribute(Session.TOKEN);
        if (token == null) {
            sendJson(resp, 401, "{\"error\":\"Sesión vencida\"}");
            return;
        }

        String method = req.getMethod();
        if (!"GET".equals(method) && !"POST".equals(method)) {
            sendJson(resp, 405, "{\"error\":\"Método no permitido\"}");
            return;
        }

        // Defensa CSRF: toda escritura debe traer el token que la página recibió al cargarse.
        if ("POST".equals(method) && !csrfMatches(req, session)) {
            sendJson(resp, 403, "{\"error\":\"Token CSRF inválido\"}");
            return;
        }

        String path = req.getPathInfo() == null ? "" : req.getPathInfo();
        if (!ALLOWED.matcher(path).matches()) {
            sendJson(resp, 404, "{\"error\":\"Ruta no disponible\"}");
            return;
        }
        String query = req.getQueryString();
        String target = query == null ? path : path + "?" + query;

        String body = null;
        if ("POST".equals(method)) {
            byte[] bytes = req.getInputStream().readNBytes(MAX_BODY_BYTES + 1);
            if (bytes.length > MAX_BODY_BYTES) {
                sendJson(resp, 413, "{\"error\":\"Solicitud demasiado grande\"}");
                return;
            }
            body = new String(bytes, StandardCharsets.UTF_8);
        }

        ApiClient.Response api;
        try {
            api = ApiClient.send(method, target, token, body);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            sendJson(resp, 504, "{\"error\":\"La API no respondió\"}");
            return;
        } catch (IOException e) {
            sendJson(resp, 502, "{\"error\":\"La API no está disponible\"}");
            return;
        }

        if (api.status() == 401) {
            session.invalidate();   // el JWT venció: hay que volver a iniciar sesión
        }
        if (!api.instance().isEmpty()) {
            resp.setHeader("X-Instance", api.instance());
        }
        sendJson(resp, api.status(), api.body() == null || api.body().isEmpty() ? "{}" : api.body());
    }

    private static boolean csrfMatches(HttpServletRequest req, HttpSession session) {
        String expected = (String) session.getAttribute(Session.CSRF);
        String provided = req.getHeader("X-CSRF-Token");
        return expected != null && provided != null
                && MessageDigest.isEqual(expected.getBytes(StandardCharsets.UTF_8), provided.getBytes(StandardCharsets.UTF_8));
    }

    private static void sendJson(HttpServletResponse resp, int status, String json) throws IOException {
        resp.setStatus(status);
        resp.setContentType("application/json");
        resp.setCharacterEncoding("UTF-8");
        resp.setHeader("Cache-Control", "no-store");
        resp.getWriter().write(json);
    }
}
