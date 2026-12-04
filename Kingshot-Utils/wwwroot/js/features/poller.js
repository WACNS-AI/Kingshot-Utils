// A page whose data is being fetched: follow /refresh/status and swap the page in when it is ready (lib/poll.js).
import { pollable } from "../lib/pending.js";
import { startPolling } from "../lib/poll.js";

if (pollable(document)) {
    startPolling();
}
