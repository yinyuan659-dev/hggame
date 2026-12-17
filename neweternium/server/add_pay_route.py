"""
add_pay_route.py - Add /pay endpoint to server.py
===================================================
Run on the Docker server to add the payment page route.

Usage:
  python3 add_pay_route.py          # patches server.py in-place
  python3 add_pay_route.py --check  # just check if already patched

What it adds:
  GET /pay         → serves pay_page.html (the WebView payment page)
  GET /pay_page    → same (alias)

Place pay_page.html in the same directory as server.py before running.
"""

import sys, os

SERVER_PY = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'server.py')

# The route code to inject
PAY_ROUTE = '''

# ── Payment page (WebView in-app purchase) ────────────────────────────
from fastapi.responses import HTMLResponse

_pay_page_html = None
def _load_pay_page():
    global _pay_page_html
    if _pay_page_html is None:
        pay_path = os.path.join(os.path.dirname(__file__), "pay_page.html")
        if os.path.exists(pay_path):
            with open(pay_path, "r", encoding="utf-8") as f:
                _pay_page_html = f.read()
        else:
            _pay_page_html = "<h1>pay_page.html not found</h1>"
    return _pay_page_html

@app.get("/pay", response_class=HTMLResponse)
@app.get("/pay_page", response_class=HTMLResponse)
async def serve_pay_page():
    """Serves the payment page for in-game WebView purchase popup."""
    return _load_pay_page()
'''

MARKER = '@app.get("/pay"'


def check():
    if not os.path.exists(SERVER_PY):
        print(f'[!] server.py not found at {SERVER_PY}')
        return False
    with open(SERVER_PY, 'r') as f:
        content = f.read()
    if MARKER in content:
        print('[✓] /pay route already present in server.py')
        return True
    print('[·] /pay route NOT yet in server.py')
    return False


def patch():
    if not os.path.exists(SERVER_PY):
        print(f'[!] server.py not found at {SERVER_PY}')
        sys.exit(1)
    with open(SERVER_PY, 'r') as f:
        content = f.read()
    if MARKER in content:
        print('[✓] Already patched, nothing to do')
        return

    # Must be registered BEFORE the catch-all routes (/api/{path} and /{path}),
    # otherwise GET /pay is swallowed and returns 404.
    anchor = '@app.api_route("/api/{path:path}"'
    if anchor in content:
        i = content.index(anchor)
        content = content[:i] + PAY_ROUTE.lstrip('\n') + '\n\n' + content[i:]
    elif 'if __name__' in content:
        content = content.replace(
            'if __name__',
            PAY_ROUTE + '\nif __name__',
            1
        )
    else:
        content += PAY_ROUTE

    with open(SERVER_PY, 'w') as f:
        f.write(content)
    print('[✓] /pay route added to server.py')
    print('    Make sure pay_page.html is in the same directory!')


if __name__ == '__main__':
    if '--check' in sys.argv:
        check()
    else:
        patch()
