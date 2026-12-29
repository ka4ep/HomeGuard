// homeguard-push.js
// Web Push subscription helper called from Settings.razor.

window.homeGuardPush = {

    // "granted" means this device will really receive something: permission alone is not
    // enough, and reporting it hid the button that creates the missing subscription.
    async getPermission() {
        if (!('Notification' in window)) return 'unsupported';
        if (Notification.permission !== 'granted') return Notification.permission;
        const registration = await navigator.serviceWorker?.getRegistration();
        return await registration?.pushManager?.getSubscription() ? 'granted' : 'default';
    },

    async subscribe(vapidPublicKey) {
        if (!('serviceWorker' in navigator) || !('PushManager' in window)) return null;

        const permission = await Notification.requestPermission();
        if (permission !== 'granted') return null;

        // `ready` never settles when registration failed (e.g. an untrusted certificate).
        const registration = await Promise.race([
            navigator.serviceWorker.ready,
            new Promise(resolve => setTimeout(() => resolve(null), 15000)),
        ]);
        if (!registration) throw new Error('The service worker is not running (is the certificate trusted?).');

        // A subscription made for another server key cannot be reused, and blocks a new one.
        await (await registration.pushManager.getSubscription())?.unsubscribe();

        const sub = await registration.pushManager.subscribe({
            userVisibleOnly:      true,
            applicationServerKey: this._urlBase64ToUint8Array(vapidPublicKey),
        });

        const json = sub.toJSON();
        return {
            endpoint: json.endpoint,
            p256dh:   json.keys.p256dh,
            auth:     json.keys.auth,
        };
    },

    _urlBase64ToUint8Array(base64String) {
        const padding = '='.repeat((4 - base64String.length % 4) % 4);
        const base64  = (base64String + padding).replace(/-/g, '+').replace(/_/g, '/');
        const raw     = atob(base64);
        return Uint8Array.from([...raw].map(c => c.charCodeAt(0)));
    },

    // setAppBadge is unsupported on Linux/Firefox and simply no-ops there — called
    // unconditionally, per contracts-spec.md §10.1: "a no-op where unsupported."
    setBadge(count) {
        if (!('setAppBadge' in navigator)) return;
        if (count > 0) navigator.setAppBadge(count).catch(() => {});
        else navigator.clearAppBadge().catch(() => {});
    },
};
