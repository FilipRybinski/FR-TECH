import { TERMS_VERSION } from '@fr-tech/shared/util-models';

/**
 * Data of the service provider shown in the terms. Replace the [bracketed]
 * placeholders before publishing (as in CV_CONFIG on /cv).
 */
export interface LegalConfig {
  /** Full name or company name of the provider. */
  operator: string;
  /** Postal address (for a company: registered office). */
  address: string;
  /** Contact e-mail for complaints, data requests and account deletion. */
  email: string;
  /** Address of the service, e.g. fr-tech.pl. */
  domain: string;
  /**
   * Version of the terms. Keep equal to the backend
   * `TermsConfiguration.CurrentVersion` (Identity), which is stored with every
   * accepted sign-up.
   */
  version: string;
}

export const LEGAL_CONFIG: Readonly<LegalConfig> = {
  operator: '[imię i nazwisko lub nazwa firmy]',
  address: '[adres]',
  email: '[adres e-mail]',
  domain: '[domena]',
  version: TERMS_VERSION,
};
