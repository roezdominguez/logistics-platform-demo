package dev.logiflow.web;

import jakarta.servlet.annotation.WebServlet;
import jakarta.servlet.http.HttpServlet;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import jakarta.servlet.http.HttpSession;
import java.io.IOException;

@WebServlet(name = "logout", urlPatterns = "/logout")
public class LogoutServlet extends HttpServlet {

    @Override
    protected void doPost(HttpServletRequest req, HttpServletResponse resp) throws IOException {
        HttpSession session = req.getSession(false);
        if (session != null) {
            Object expected = session.getAttribute(Session.CSRF);
            if (expected != null && expected.equals(req.getParameter("csrf"))) {
                session.invalidate();
            }
        }
        resp.sendRedirect(req.getContextPath() + "/");
    }
}
