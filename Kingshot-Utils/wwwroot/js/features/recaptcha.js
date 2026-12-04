// reCAPTCHA v3: a token for the form's action, fetched as the form is sent.
// Tokens expire after two minutes, so one is asked for at submit time, put in the hidden field, and the form is sent
// again. If Google's script never loaded, the form goes as it is and the server refuses it with its own message.
import { first } from "../shared/once.js";

if (first("recaptcha")) {
    document.addEventListener("submit", function (e) {
        var form = e.target;
        var field = form && form.querySelector ? form.querySelector("input[data-recaptcha-v3]") : null;
        if (!field || field.value || form.hasAttribute("data-recaptcha-fallback") || !window.grecaptcha || !window.grecaptcha.ready) {
            return;
        }
        e.preventDefault();
        if (form.getAttribute("data-recaptcha-busy")) {
            return;
        }
        form.setAttribute("data-recaptcha-busy", "1");
        var submitter = e.submitter || null;
        function send() {
            form.removeAttribute("data-recaptcha-busy");
            if (form.requestSubmit) {
                form.requestSubmit(submitter && submitter.form === form ? submitter : undefined);
            } else {
                form.submit();
            }
        }
        function submitWithoutToken() {
            // The server can show its normal verification message. Do not intercept the fallback submit again.
            form.setAttribute("data-recaptcha-fallback", "1");
            try {
                send();
            } finally {
                form.removeAttribute("data-recaptcha-fallback");
            }
        }
        window.grecaptcha.ready(function () {
            window.grecaptcha.execute(field.getAttribute("data-recaptcha-v3"), { action: field.getAttribute("data-recaptcha-action") || "submit" })
                .then(function (token) {
                    if (!token) {
                        submitWithoutToken();
                        return;
                    }
                    field.value = token;
                    send();
                }, submitWithoutToken);
        });
    }, true);
}
