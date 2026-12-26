package dev.logiflow.web;

import jakarta.servlet.ServletException;
import jakarta.servlet.annotation.WebServlet;
import jakarta.servlet.http.HttpServlet;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import jakarta.servlet.http.HttpSession;
import java.io.IOException;
import java.security.SecureRandom;
import java.util.Base64;
import java.util.logging.Level;
import java.util.logging.Logger;
import org.json.JSONObject;

@WebServlet(name = "login", urlPatterns = "/login")
public class LoginServlet extends HttpServlet {

    private static final Logger LOG = Logger.getLogger(LoginServlet.class.getName());
    private static final SecureRandom RANDOM = new SecureRandom();

    @Override
    protected void doPost(HttpServletRequest req, HttpServletResponse resp) throws ServletException, IOException {
        String username = req.getParameter("username");
        String password = req.getParameter("password");
        if (username == null || username.isBlank() || password == null || password.isEmpty()) {
            fail(req, resp, "Completá usuario y contraseña.");
            return;
        }

        ApiClient.Response api;
        try {
            String body = new JSONObject().put("username", username.trim()).put("password", password).toString();
            api = ApiClient.send("POST", "/auth/login", null, body);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            fail(req, resp, "La API no respondió. Intentá de nuevo.");
            return;
        } catch (IOException e) {
            LOG.log(Level.WARNING, "No se pudo contactar a la API", e);
            fail(req, resp, "La API no respondió. Intentá de nuevo.");
            return;
        }

        if (api.status() == 429) {
            fail(req, resp, "Demasiados intentos. Esperá un minuto.");
            return;
        }
        if (api.status() != 200) {
            fail(req, resp, "Usuario o contraseña incorrectos.");
            return;
        }

        JSONObject json = new JSONObject(api.body());

        // Sesión nueva al autenticar: evita fijación de sesión.
        HttpSession old = req.getSession(false);
        if (old != null) {
            old.invalidate();
        }
        HttpSession session = req.getSession(true);
        session.setAttribute(Session.TOKEN, json.getString("token"));
        session.setAttribute(Session.USER, json.getJSONObject("user").toString());
        session.setAttribute(Session.CSRF, newCsrfToken());

        resp.sendRedirect(req.getContextPath() + "/app.jsp");
    }

    private static void fail(HttpServletRequest req, HttpServletResponse resp, String message)
            throws ServletException, IOException {
        req.setAttribute("error", message);
        req.getRequestDispatcher("/index.jsp").forward(req, resp);
    }

    private static String newCsrfToken() {
        byte[] bytes = new byte[32];
        RANDOM.nextBytes(bytes);
        return Base64.getUrlEncoder().withoutPadding().encodeToString(bytes);
    }
}
