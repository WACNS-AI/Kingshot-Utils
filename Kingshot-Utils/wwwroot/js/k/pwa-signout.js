// Signing out takes this browser's push endpoint along, so the server drops the device and the old account's alerts stop here.
// pwa.js holds the form (and any second click while this runs) and imports this module only when a sign-out form is submitted.
export async function signOut(form) {
    try {
        const wait = new Promise((resolve) => setTimeout(() => resolve(null), 1500));
        const registration = await Promise.race([navigator.serviceWorker.getRegistration(), wait]);
        const sub = registration ? await Promise.race([registration.pushManager.getSubscription(), wait]) : null;
        if (sub) {
            const input = document.createElement("input");
            input.type = "hidden";
            input.name = "pushEndpoint";
            input.value = sub.endpoint;
            form.appendChild(input);
        }
    } catch {}
    form.submit(); // submit() fires no submit event, so pwa.js does not hold the form again
    delete form.dataset.p; // a page restored from the back cache can sign out again
}
