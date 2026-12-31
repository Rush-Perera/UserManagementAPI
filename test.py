"""Run from the project directory with Python 3.9+ and the .NET 8 SDK."""
import json, os, secrets, subprocess, tempfile, time
from urllib.request import Request, urlopen
from urllib.error import HTTPError, URLError

subprocess.run(["dotnet", "build", "--nologo"], check=True)
root = "http://127.0.0.1:5179"
token = secrets.token_hex(32)
log = tempfile.TemporaryFile()
server = subprocess.Popen(["dotnet", "bin/Debug/net8.0/UserManagementAPI.dll", "--urls", root],
    env=dict(os.environ, API_TOKEN=token, DOTNET_ENVIRONMENT="Testing"), stdout=log, stderr=log)

def call(method, path, expected, data=None, key=token):
    headers = {"Content-Type": "application/json"}
    if key:
        headers["Authorization"] = "Bearer " + key
    body = json.dumps(data).encode() if data is not None else None
    try:
        response = urlopen(Request(root + path, body, headers, method=method), timeout=4)
    except HTTPError as error:
        response = error
    with response:
        result = json.loads(response.read() or b"null")
        assert response.status == expected, (method, path, response.status, result)
        if expected >= 400:
            assert result["error"]
        if expected == 201:
            assert response.headers["Location"] == "/users/" + str(result["id"])
        print(method, path, expected)
        return result

try:
    for _ in range(100):
        if server.poll() is not None:
            raise RuntimeError("Server failed to start. Check port 5179.")
        try:
            call("GET", "/users", 401, key=None)
            break
        except URLError:
            time.sleep(.1)
    else:
        raise TimeoutError("API unavailable")
    call("GET", "/users", 401, key="wrong")
    ada = {"name": "Ada", "email": "ada@example.org"}
    call("POST", "/users", 400, dict(ada, name="  "))
    call("POST", "/users", 400, dict(ada, email="invalid"))
    first = call("POST", "/users", 201, ada)
    call("POST", "/users", 409, dict(ada, email="ADA@example.org"))
    assert call("GET", "/users/1", 200) == first
    call("PUT", "/users/1", 400, {})
    call("PUT", "/users/8", 404, ada)
    changed = call("PUT", "/users/1", 200, {"name":"Lin", "email":"lin@example.org"})
    assert changed["name"] == "Lin"
    second = call("POST", "/users", 201, ada)
    assert call("GET", "/users?limit=1", 200) == [changed]
    call("GET", "/users?limit=0", 400)
    call("DELETE", "/users/1", 204)
    assert call("GET", "/users?after=1", 200) == [second]
    call("GET", "/users/1", 404)
    call("DELETE", "/users/1", 404)
    assert call("GET", "/test/error", 500) == {"error":"Internal server error."}
    assert call("GET", "/users", 200) == [second]
finally:
    server.terminate()
    server.wait(timeout=10)
    log.seek(0)
    output = log.read().decode()
    log.close()
for entry in ["GET /users 401", "POST /users 201", "DELETE /users/1 204", "GET /test/error 500"]:
    assert "Audit " + entry in output, entry
assert token not in output
print("All API and audit checks passed.")
