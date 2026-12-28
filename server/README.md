# My Turn revival server (TypeScript / Node 22+)

A copy of the revival's game server for local testing. Setup, ports and settings: [docs/TEST_SERVER.md](../docs/TEST_SERVER.md). Messages: [docs/SERVER_API.md](../docs/SERVER_API.md).

```
npm ci
npm run dev                    # starts it and reloads on changes
npx tsx tools/test_<name>.ts   # the tests (one per feature or fixed bug)
```
