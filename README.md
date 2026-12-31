# UserManagementAPI

A .NET 8 minimal API for TechHive’s HR and IT teams. Create and update users, look up a single person, or page through the directory. Records live in memory and reset when the process exits.

## Try it locally

Install the .NET 8 SDK and Python 3.9 or later. From the project folder, run `python test.py`. This starts an isolated server on localhost port 5179, checks 19 HTTP requests and audit logs, then shuts the server down. On systems where Python is installed as python3, use that command instead.

For an interactive run, use Bash with Python 3 and curl. Keep the same terminal open for the requests.

```bash
export API_TOKEN="$(python3 -c 'import secrets; print(secrets.token_hex(32))')"
dotnet run --no-launch-profile --urls http://127.0.0.1:5180 &
server=$!
# Wait for the listening message before running the requests.
url=http://127.0.0.1:5180/users
auth="Authorization: Bearer $API_TOKEN"
curl -i -H "$auth" -H 'Content-Type: application/json' -d '{"name":"Ada","email":"ada@example.org"}' "$url"
curl -i -H "$auth" "$url?after=0&limit=10"
curl -i -H "$auth" "$url/1"
curl -i -X PUT -H "$auth" -H 'Content-Type: application/json' -d '{"name":"Ada Lee","email":"ada@example.org"}' "$url/1"
curl -i -X DELETE -H "$auth" "$url/1"
kill "$server"
unset API_TOKEN auth
```

## HTTP contract

| Method and route | Success | Failure examples |
| --- | --- | --- |
| GET /users | 200, array in ascending ID order | 400 for invalid paging |
| GET /users/{id} | 200, user | 404 for unknown ID |
| POST /users | 201 with Location and created user | 400 for invalid data, 409 for duplicate email |
| PUT /users/{id} | 200, replaced user | 400, 404 or 409 |
| DELETE /users/{id} | 204, empty body | 404 for unknown ID |

POST and PUT require a nonblank name up to 100 characters and an email up to 254 characters. Email comparisons ignore case. Use the last returned ID as the next page’s `after` cursor. The default page size is 50 and the maximum is 100.

## Debugging and middleware

- A lock keeps the email index and user records consistent during writes. Reads use indexed lookup and a bounded snapshot. A deleted cursor still points to the correct next page.
- The outer exception handler logs unexpected failures and returns a generic JSON error. Only the Testing environment exposes GET /test/error for fault injection.
- Bearer authentication rejects missing or incorrect tokens with 401. Rejections are logged before the pipeline stops. For accepted requests, logging records method, path and final status after the response finishes.
- The test suite checks validation, an email change followed by reuse, missing IDs, paging, authorization, failure recovery and audit output.

## Development notes

The course activities covered Copilot assistance with CRUD scaffolding, debugging validation and missing records, and ordering middleware. This repository contains a Codex-assisted implementation and executable regression checks. Review the code and test results before adapting it.

Use synthetic data locally. A shared token and volatile storage are for demonstration. A deployed HR service needs HTTPS, a managed identity provider, role-based authorization and durable storage.
