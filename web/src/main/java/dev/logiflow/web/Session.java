package dev.logiflow.web;

/** Atributos de sesión. El JWT queda del lado del servidor y nunca se envía al navegador. */
public final class Session {

    public static final String TOKEN = "logiflow.token";
    public static final String USER = "logiflow.user";
    public static final String CSRF = "logiflow.csrf";

    private Session() { }
}
