// A page whose data is being fetched: follow /refresh/status and swap the page in when it is ready (shared/poll.js).
import { pollable } from "../shared/pending.js";
import { startPolling } from "../shared/poll.js";

if (pollable(document)) {
    startPolling();
}
