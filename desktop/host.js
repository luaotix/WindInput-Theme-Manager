import { createHostBridge } from './bridge.js';

// The window owns one bridge. The entry point subscribes the feature handlers before the first request.
let bridge;
export function connectHost(handlers){
  bridge=createHostBridge(window.chrome.webview,handlers);
  window.addEventListener('pagehide',bridge.disconnect,{once:true});
  return bridge;
}
export function send(...args){return bridge.send(...args);}

export { bridge };
