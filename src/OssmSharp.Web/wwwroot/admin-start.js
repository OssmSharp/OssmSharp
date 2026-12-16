import { initialize } from "./connection-ui.js";
import { initializeTheme } from "./theme.js";

initializeTheme();
const connection = initialize();
try {
  await Blazor.start({ circuit: connection.circuit });
} catch {
  connection.failed();
}
