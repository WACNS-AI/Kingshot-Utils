// Shared step: asks the test site's helper at CALL (a path such as /__phone/settings?HomeKingdomId=) to change its state,
// from the machine Maestro runs on (HOST, not the phone's address for it). Fails the check if the helper refuses.
var response = http.get(HOST + CALL);
if (response.status !== 200) {
  throw new Error(CALL + ' answered ' + response.status + ': ' + response.body);
}
output.site = response.body;
