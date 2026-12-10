import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';

if (new URLSearchParams(location.search).has('web-vitals')) {
  void import('./app/web-vitals-debug')
    .then(({ logWebVitals }) => logWebVitals())
    .catch(console.error);
}

bootstrapApplication(App, appConfig).catch((err) => console.error(err));
