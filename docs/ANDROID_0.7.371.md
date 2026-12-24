# CalorieContext for Android v0.7.371

Version code 372 · Device test build

Install `CalorieContext_v0.7.371_Android-ARM64-Phone.apk` over the earlier phone test build. This includes the [Phase 5 changes](ANDROID_0.7.370.md).

## Check a change in weight

1. In Profile, complete the inputs for an estimate and choose **Recommended**. Under Daily targets, select **Ask before updating**. The default is to review each change in rounded daily calories. A saved 25 or 50 kcal threshold still applies.
2. Note the current calorie and macro targets. Save a different weight in today’s check-in. Confirm the review shows the previous and new measurements, estimated BMR, maintenance and proposed daily targets.
3. Choose **Keep current targets**. Verify the weight is saved and the targets are unchanged. Saving an identical measurement again should not repeat the prompt.
4. Change the weight again and choose **Apply from tomorrow**. Verify today and yesterday keep their targets. Select tomorrow in the calendar and check the new calorie and macro values. A specific day or week override still takes precedence.
5. Return to Profile. Confirm the effective date is visible and the weight goal is unchanged. Approving another check-in today replaces the pending change. Check that the new date and values survive restarting the app.

## Connect a fitness app

In **Set up profile**, continue past Activity level. The new optional step works on first setup and when editing a profile. **Skip for now** continues with your draft and requests no permissions. You can go back and finish setup without linking a device.

Sync the watch in its companion app, such as Fitbit, Garmin Connect or Samsung Health. Allow that app to share readings with Health Connect. Open Health Connect in CalorieContext, choose which readings to allow and check the source and date of the results. Returning to setup should show the access count. Permissions are independent of saving a profile. If a reading is missing, use **Check connection**. Import individual weights or workouts after finishing setup. Existing Health access rules apply.

## Scan a medication or supplement

Use **Medications & supplements → Scan package**. This is independent of the Foods scanner and its automatic online lookup setting. The package scanner checks local barcode links first. For a new product you can enter it manually, link a saved item, or confirm an online lookup. There is no country selector.

| Package marking | Lookup |
| --- | --- |
| Retail barcode | Local link, then optional [openFDA OTC records](https://open.fda.gov/apis/drug/ndc/understanding-the-api-results/) and [NIH dietary supplement labels](https://dsld.od.nih.gov/api-guide). The label UPC must match. |
| NDC | The printed US package number is checked against OTC drug packages. Include the dashes when available. |
| DIN | [Health Canada Drug Product Database](https://health-products.canada.ca/dpd-bdpp/search?lang=eng) for human drugs. |
| NPN | [Health Canada licensed natural health products](https://health-products.canada.ca/lnhpd-bdpsnh/?lang=eng). |

The printed number can be typed or recognized from a label photo on the phone. A retail barcode alone may have no match. [Health Canada removed UPC values from its drug packaging data](https://produits-sante.canada.ca/api/documentation/dpd-documentation-en.html?wbdisable=true). Try the printed code on the same package. Confirm the name, form and strength against the package. A listing can be archived or shared by multiple labels. The scanner does not set an amount or log taking the item.

For example, [Webber Naturals Probiotic 50 Billion](https://webbernaturals.com/collections/digestive-health/products/probiotic-50-billion) lists UPC 625273031973 and NPN 80073569. On that package, check the UPC, then use **Scan printed number** or type **NPN 80073569**. Confirm the online search, compare the matches and save the correct item with the barcode linked. Scan it again offline. It should open the saved item for review. Test unlinking or replacing the code and verify a second saved item cannot claim the same code.

Camera images stay on the phone during recognition. A confirmed online query uses the product identifier and may request linked product records. See Privacy and permissions for the services used. The local links are included in Android backups. Help Centre has 51 lessons, including the scanner and watch setup.

## Additional checks

- On Android 13, confirm NPN 80073569 returns matching product labels. Older trust stores can lack the public Sectigo R46 root used by Health Canada. The packaged public certificate is scoped only to `health-products.canada.ca` on API 24–34. Android 15 and later use only system trust. [Android configuration guide](https://developer.android.com/privacy-and-security/security-config) · [Root certificate record](https://ccadb.my.salesforce-sites.com/mozilla/PrintViewForCase?CaseNumber=00001215).

- Record a future weight in a test diary, then edit today's weight. Profile uses the latest measurement through today. A future record becomes eligible on its own date.
- If the current goal cannot generate a loss or gain estimate, the review can offer maintenance when eligible. Applying that alternative always needs confirmation, including in automatic mode. The eligibility checks still apply.
- **Keep targets fixed** leaves the plan alone. Manual entries and custom grams retain their existing settings. With **Automatically update** on a Recommended plan, verify tomorrow’s date in the dashboard notice and try Undo. A confirmed Health Connect weight import can prompt for review but never silently changes targets.
- Use an Android backup in a separate test diary to verify scheduled changes survive a restore. A review kept open across midnight must be reopened before applying a change.

## Verification for build 372

All 218 automated check groups passed. The phone, emulator and combined test APKs passed signature, checksum, alignment and archive checks. Their signing certificate and 18 requested permissions match v0.7.370.

On the Android 13 test emulator, approving a Recommended change preserved today's 1,622 kcal and set tomorrow to 1,644 kcal. The optional Health Connect step opened the availability check and **Skip for now** continued to Health Advisor. Confirm live read permissions and sync separately on an Android 14 or newer phone with a connected fitness app.

Live lookups returned US OTC and supplement labels. For the Canadian example, the scanner recognized NPN 80073569 from a test image. The Health Canada results included Probiotic 50 Billion. After confirmation, entering the same UPC again found the saved item without logging a dose. Test the physical camera separately with the package in hand.
