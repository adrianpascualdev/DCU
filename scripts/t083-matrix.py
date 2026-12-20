#!/usr/bin/env python3
"""Matriz HTTP T083 reproducible contra el host integrado de G1 Identity.

34 casos contractuales con tokens reales:
  - /me (15, incluida la cookie de sesión dedicada)
  - verificación G3 (8)
  - contactos G4 (6)
  - delegaciones G2/G3 (5)

El caso A35 exige que /me acepte la cookie de sesión dedicada emitida por el
host, sin Authorization, y devuelva el sid de la sesión.

Variables de entorno:
  G1_T083_BASE_URL   Base del host (por defecto https://localhost:7180)
  G1_T083_G3_SECRET  Secreto local de g3-service
  G1_T083_G4_SECRET  Secreto local de g4-service

El host debe ejecutarse en Development/Testing con los clientes intergrupales
configurados. El script no versiona secretos ni crea recursos externos.
"""

from __future__ import annotations

import base64
import hashlib
import html
import json
import os
import re
import secrets
import ssl
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from http.cookiejar import CookieJar

BASE = os.environ.get("G1_T083_BASE_URL", "https://localhost:7180").rstrip("/")
SECRETS = {
    "g3-service": os.environ.get("G1_T083_G3_SECRET", ""),
    "g4-service": os.environ.get("G1_T083_G4_SECRET", ""),
}
REDIRECT_URI = "https://localhost:5173/auth/callback"
SSL_CONTEXT = ssl._create_unverified_context()


class NoRedirect(urllib.request.HTTPRedirectHandler):
    """Devuelve la respuesta 3xx en lugar de seguirla."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class RateLimitedError(Exception):
    """El host respondió 429; el flujo de autorización debe reiniciarse."""

    def __init__(self, retry_after: int):
        super().__init__(f"429 Too Many Requests (Retry-After={retry_after}s)")
        self.retry_after = retry_after


def opener_with_cookies() -> urllib.request.OpenerDirector:
    return urllib.request.build_opener(
        NoRedirect(),
        urllib.request.HTTPCookieProcessor(CookieJar()),
        urllib.request.HTTPSHandler(context=SSL_CONTEXT),
    )


def request(opener, method: str, url: str, *, form=None, body=None, headers=None, retry_on_rate_limit: bool = True):
    """Ejecuta una petición respetando el rate limit real del host.

    Las llamadas que consumen un request_uri de un solo uso pasan
    retry_on_rate_limit=False: tras un 429 no se reintenta la misma petición,
    sino que el flujo completo se reinicia con un request_uri nuevo.
    """
    request_headers = dict(headers or {})
    data = None
    if form is not None:
        data = urllib.parse.urlencode(form).encode("utf-8")
        request_headers["Content-Type"] = "application/x-www-form-urlencoded"
    elif body is not None:
        data = json.dumps(body).encode("utf-8")
        request_headers["Content-Type"] = "application/json"

    prepared = urllib.request.Request(url, data=data, headers=request_headers, method=method)
    attempts = 12 if retry_on_rate_limit else 1
    for attempt in range(attempts):
        try:
            return opener.open(prepared, timeout=30)
        except urllib.error.HTTPError as error:
            if error.code != 429:
                return error
            retry_after = error.headers.get("Retry-After")
            wait = int(retry_after) if retry_after and retry_after.isdigit() else 61
            error.close()
            if not retry_on_rate_limit:
                raise RateLimitedError(wait)
            if attempt + 1 < attempts:
                time.sleep(wait + 1)
    return opener.open(prepared, timeout=30)


def read_json(response):
    raw = response.read()
    if not raw:
        return {}
    return json.loads(raw.decode("utf-8"))


def web_token(client_id: str, scope: str, persona: str) -> dict:
    for attempt in range(12):
        try:
            return _web_token_once(client_id, scope, persona)
        except RateLimitedError as error:
            if attempt == 11:
                raise
            time.sleep(error.retry_after + 1)
    raise RuntimeError("No se pudo completar el flujo de autorización tras los reintentos.")


def _web_token_once(client_id: str, scope: str, persona: str) -> dict:
    opener = opener_with_cookies()
    verifier = base64.urlsafe_b64encode(secrets.token_bytes(48)).rstrip(b"=").decode()
    challenge = base64.urlsafe_b64encode(
        hashlib.sha256(verifier.encode("utf-8")).digest()
    ).rstrip(b"=").decode()
    query = urllib.parse.urlencode(
        {
            "client_id": client_id,
            "redirect_uri": REDIRECT_URI,
            "response_type": "code",
            "scope": scope,
            "code_challenge": challenge,
            "code_challenge_method": "S256",
            "state": secrets.token_urlsafe(8),
        }
    )
    first = request(opener, "GET", f"{BASE}/connect/authorize?{query}", retry_on_rate_limit=False)
    assert first.status == 302, (client_id, scope, "authorize", first.status)
    second = request(opener, "GET", urllib.parse.urljoin(BASE + "/", first.headers["Location"]), retry_on_rate_limit=False)
    assert second.status == 302, (client_id, scope, "step2", second.status)
    selector_url = urllib.parse.urljoin(BASE + "/", second.headers["Location"])
    selector_query = urllib.parse.parse_qs(urllib.parse.urlparse(selector_url).query)
    request_uri = selector_query["requestUri"][0]
    client_q = selector_query["clientId"][0]
    page = request(opener, "GET", selector_url, retry_on_rate_limit=False)
    assert page.status == 200, (client_id, "selector", page.status)
    page_html = page.read().decode("utf-8")
    match = re.search(r'data-antiforgery="([^"]+)"', page_html)
    assert match, (client_id, "antiforgery ausente")
    antiforgery = html.unescape(match.group(1))
    selection = request(
        opener,
        "POST",
        f"{BASE}/identity/select-persona",
        form={
            "requestUri": request_uri,
            "clientId": client_q,
            "personaKey": persona,
            "__RequestVerificationToken": antiforgery,
        },
        retry_on_rate_limit=False,
    )
    assert selection.status == 303, (client_id, "select", selection.status)
    final = request(opener, "GET", urllib.parse.urljoin(BASE + "/", selection.headers["Location"]), retry_on_rate_limit=False)
    assert final.status == 302, (client_id, "authorize-final", final.status)
    code = urllib.parse.parse_qs(urllib.parse.urlparse(final.headers["Location"]).query)["code"][0]
    token_response = request(
        opener,
        "POST",
        f"{BASE}/connect/token",
        form={
            "grant_type": "authorization_code",
            "client_id": client_id,
            "code": code,
            "redirect_uri": REDIRECT_URI,
            "code_verifier": verifier,
        },
        retry_on_rate_limit=False,
    )
    assert token_response.status == 200, (client_id, "token", token_response.status)
    payload = read_json(token_response)
    return {
        "access_token": payload["access_token"],
        "id_token": payload.get("id_token"),
        "opener": opener,
    }


def service_token(client_id: str, scope: str) -> str:
    secret = SECRETS.get(client_id, "")
    assert secret, f"Falta G1_T083_{client_id.upper().replace('-', '_')}_SECRET"
    response = request(
        urllib.request.build_opener(
            NoRedirect(), urllib.request.HTTPSHandler(context=SSL_CONTEXT)
        ),
        "POST",
        f"{BASE}/connect/token",
        form={
            "grant_type": "client_credentials",
            "client_id": client_id,
            "client_secret": secret,
            "scope": scope,
        },
    )
    assert response.status == 200, (client_id, scope, response.status)
    return read_json(response)["access_token"]


def call(method: str, path: str, token=None, opener=None, body=None):
    headers = {}
    if token:
        headers["Authorization"] = "Bearer " + token
    client = opener or urllib.request.build_opener(
        NoRedirect(), urllib.request.HTTPSHandler(context=SSL_CONTEXT)
    )
    return request(client, method, BASE + path, body=body, headers=headers)


def main() -> int:
    g2_deportiva = web_token("g2-web", "openid profile deportiva.api", "admin.club")
    g3_socios = web_token("g3-web", "openid profile socios.api", "admin.club")
    g3_identity = web_token("g3-web", "openid profile identity.api", "admin.club")
    g4_g4 = web_token("g4-web", "openid profile g4.api", "admin.club")
    g4_identity = web_token("g4-web", "openid profile identity.api", "admin.club")
    g3_tutor = web_token("g3-web", "openid profile identity.api", "tutor.familiar")
    g3_service = service_token("g3-service", "identity.api")
    g4_service = service_token("g4-service", "identity.api")
    g4_deportiva = service_token("g4-service", "deportiva.api")
    g4_socios = service_token("g4-service", "socios.api")

    contacts_body = {"purpose": "club-notification", "userIds": ["usr_member_active"]}
    cases = [
        ("A01", "GET", "/api/v1/identity/me", None, None, 401),
        ("A02", "GET", "/api/v1/identity/me", "invalid-token", None, 401),
        ("A03", "GET", "/api/v1/identity/me", g2_deportiva["access_token"], None, 401),
        ("A04", "GET", "/api/v1/identity/me", g3_socios["access_token"], None, 401),
        ("A05", "GET", "/api/v1/identity/me", g4_g4["access_token"], None, 401),
        ("A06", "GET", "/api/v1/identity/me", g4_deportiva, None, 401),
        ("A07", "GET", "/api/v1/identity/me", g4_socios, None, 401),
        ("A08", "GET", "/api/v1/identity/me", g3_service, None, 403),
        ("A09", "GET", "/api/v1/identity/me", g4_service, None, 403),
        ("A10", "GET", "/api/v1/identity/me", g3_identity["access_token"], None, 200),
        ("A11", "GET", "/api/v1/identity/me", g4_identity["access_token"], None, 200),
        ("A12", "GET", "/api/v1/identity/me", g3_identity["id_token"], None, 401),
        ("A13", "GET", "/api/v1/identity/me", g3_identity["access_token"], g3_identity["opener"], 200),
        ("A14", "GET", "/api/v1/identity/me", g2_deportiva["access_token"], g3_identity["opener"], 401),
        ("B15", "GET", "/api/v1/identity/users/usr_member_active/verification", None, None, 401),
        ("B16", "GET", "/api/v1/identity/users/usr_member_active/verification", "invalid-token", None, 401),
        ("B17", "GET", "/api/v1/identity/users/usr_member_active/verification", g3_service, None, 200),
        ("B18", "GET", "/api/v1/identity/users/usr_inactive/verification", g3_service, None, 200),
        ("B19", "GET", "/api/v1/identity/users/usr_does_not_exist/verification", g3_service, None, 404),
        ("B20", "GET", "/api/v1/identity/users/usr_member_active/verification", g4_deportiva, None, 401),
        ("B21", "GET", "/api/v1/identity/users/usr_member_active/verification", g4_service, None, 403),
        ("B22", "GET", "/api/v1/identity/users/usr_member_active/verification", g3_identity["access_token"], None, 403),
        ("C23", "POST", "/api/v1/identity/contacts/lookup", None, None, 401),
        ("C24", "POST", "/api/v1/identity/contacts/lookup", "invalid-token", None, 401),
        ("C25", "POST", "/api/v1/identity/contacts/lookup", g4_service, None, 200),
        ("C26", "POST", "/api/v1/identity/contacts/lookup", g4_deportiva, None, 401),
        ("C28", "POST", "/api/v1/identity/contacts/lookup", g3_service, None, 403),
        ("C29", "POST", "/api/v1/identity/contacts/lookup", g4_identity["access_token"], None, 403),
        ("D30", "GET", "/api/v1/identity/me/delegations/usr_player_minor", None, None, 401),
        ("D31", "GET", "/api/v1/identity/me/delegations/usr_player_minor", g4_deportiva, None, 403),
        ("D32", "GET", "/api/v1/identity/me/delegations/usr_player_minor", g3_service, None, 403),
        ("D33", "GET", "/api/v1/identity/me/delegations/usr_player_minor", g3_tutor["access_token"], None, 200),
        ("D34", "GET", "/api/v1/identity/me/delegations/usr_player_minor", g2_deportiva["access_token"], None, 401),
    ]

    rows = []
    failures = 0
    for name, method, path, token, case_opener, expected in cases:
        body = contacts_body if path.endswith("/contacts/lookup") else None
        response = call(method, path, token=token, opener=case_opener, body=body)
        actual = response.status
        detail = ""
        if actual != expected:
            failures += 1
            try:
                detail = read_json(response).get("code", "")
            except Exception:
                detail = response.read().decode("utf-8", errors="replace")[:80]
        rows.append((name, method, path, expected, actual, "OK" if actual == expected else "FALLO", detail))

    # Caso obligatorio 34: /me solo con la cookie de sesión dedicada.
    cookie_only = call("GET", "/api/v1/identity/me", opener=g3_identity["opener"])
    cookie_status = cookie_only.status
    cookie_detail = ""
    try:
        cookie_body = read_json(cookie_only)
    except Exception:
        cookie_body = {}
    session_id = str(cookie_body.get("sessionId", ""))
    cookie_ok = cookie_status == 200 and session_id.startswith("ses_")
    if not cookie_ok:
        failures += 1
        cookie_detail = cookie_body.get("code", "") or f"sessionId={session_id!r}"
    rows.append((
        "A35",
        "GET",
        "/api/v1/identity/me",
        200,
        cookie_status,
        "OK" if cookie_ok else "FALLO",
        cookie_detail,
    ))

    print(f"{'#':<5} {'M':<4} {'Ruta':<48} {'Esperado':>8} {'Real':>5} {'Resultado':<8} Detalle")
    for row in rows:
        print(f"{row[0]:<5} {row[1]:<4} {row[2]:<48} {row[3]:>8} {row[4]:>5} {row[5]:<8} {row[6]}")
    print()
    print(f"Total: {len(rows)}; correctos: {len(rows) - failures}; fallos: {failures}")
    print(f"Cookie-only /me: esperado 200 con sid, real {cookie_status} ({session_id or 'sin sid'})")

    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
