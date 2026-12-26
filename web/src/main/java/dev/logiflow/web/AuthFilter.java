package dev.logiflow.web;

import jakarta.servlet.FilterChain;
import jakarta.servlet.ServletException;
import jakarta.servlet.annotation.WebFilter;
import jakarta.servlet.http.HttpFilter;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import jakarta.servlet.http.HttpSession;
import java.io.IOException;

/** Protege las páginas internas y agrega cabeceras de seguridad a todas las respuestas. */
@WebFilter(urlPatterns = "/*")
public class AuthFilter extends HttpFilter {

    @Override
    protected void doFilter(HttpServletRequest req, HttpServletResponse resp, FilterChain chain)
            throws IOException, ServletException {
        resp.setHeader("X-Content-Type-Options", "nosniff");
        resp.setHeader("X-Frame-Options", "DENY");
        resp.setHeader("Referrer-Policy", "same-origin");
        resp.setHeader("Content-Security-Policy",
                "default-src 'self'; style-src 'self'; script-src 'self'; img-src 'self' data:; frame-ancestors 'none'");

        String path = req.getRequestURI().substring(req.getContextPath().length());
        if (path.equals("/app.jsp")) {
            HttpSession session = req.getSession(false);
            if (session == null || session.getAttribute(Session.TOKEN) == null) {
                resp.sendRedirect(req.getContextPath() + "/");
                return;
            }
        }
        chain.doFilter(req, resp);
    }
}
