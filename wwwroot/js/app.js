import { FileApi } from "./api.js?v=5";
import { FileBrowser } from "./browser.js?v=5";
import { Dialog } from "./dialog.js";
import { Router } from "./router.js?v=5";

const router = new Router();
const browser = new FileBrowser({
    router,
    api: new FileApi(),
    dialog: new Dialog(document.querySelector("#dialog")),
    root: document.querySelector("#app")
});

router.subscribe(() => browser.onRoute());
browser.onRoute();
