# Support Display Profiles

Open **Update → Voluntary donations** to see the destination before choosing **Donate with PayPal**. The button opens [the PayPal checkout](https://www.paypal.com/ncp/payment/YPWW7MNW4SMMJ) in your default browser. Review the recipient, amount and currency before confirming. Donations are optional and unlock no extra features.

The app passes only the payment link to your browser. It adds no device identifiers, profiles, email addresses, amounts or tracking parameters. It never receives payment credentials or confirmation.

The URL contains a payment ID. PayPal may still display account details during checkout or on a receipt. Review the [PayPal privacy notice](https://www.paypal.com/us/legalhub/paypal/privacy-full).

## Maintaining the link

The build embeds the URL from `PayPal.txt`. The app reads an adjacent text file only when the embedded resource is empty. To change the destination, update the source file and `.github/FUNDING.yml`, rebuild, and verify both links. Keep credentials out of the repository.

The app accepts direct HTTPS payment links under `www.paypal.com/ncp/payment/` and hosted donation buttons. It rejects profile links, other domains and extra parameters. See [PayPal payment links](https://developer.paypal.com/payment-links-buttons/troubleshooting/) and [GitHub sponsorship settings](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/displaying-a-sponsor-button-in-your-repository).
