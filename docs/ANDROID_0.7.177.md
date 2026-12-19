# CalorieContext for Android v0.7.177

## Find food by photo

Open **Foods → ⋮ → Find food by photo**. Choose **Take photo** or **Choose photo**. Center one dish and fill the frame. For a plate with several foods, try them individually.

Tap a suggested dish name to search the local food catalog. The names are alternatives for the same photo. You can also choose **Type a name** or cancel. Verify the actual food, preparation and portion in the usual food screens before logging. The photo alone never creates an entry.

This optional search runs on the phone. CalorieContext does not upload the image or add it to the diary or its backups. Temporary captures use the existing camera cache and are removed after processing. A selected original stays in its original location. Opening an image from a cloud-based photo provider may require that provider to download it first.

The search suggests dish names only. It cannot verify ingredients, hidden oils, allergens, portions or nutrition. For a packaged food, try the existing barcode or Nutrition Facts scanner. Use the package label to check ingredients.

## Test on a Galaxy

1. Choose **Settings → Export Android backup** and keep the ZIP outside the app. Open the ARM64 phone APK and select **Update**. Keep the installed copy if Android rejects the update.
2. Try an existing local photo in airplane mode. Choose a suggestion and check that **All sources** shows food matches. Review or change the portion before adding anything.
3. Try a new photo. If camera permission is off, **Choose photo** is still available. A weak match offers manual entry.
4. Cancel at the picker or suggestion list. Confirm that the original search is unchanged and the diary has no unexpected entries. Reopen the app to check that the original source preference was preserved.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The tests verify model identity, label order, RGB conversion, ranking, filtering and fallback behavior.

The APK contains Google's [AIY dish model v1](https://www.kaggle.com/models/google/aiy/tfLite/vision-classifier-food-v1/1) as `aiy-food-v1.tflite`. The runtime uses the model's actual quantized 192 × 192 RGB input and 2,024 output scores, including background. The English label file is copied verbatim from the model's `probability-labels-en.txt` so the classifier can load without a second in-memory copy of the model. Recheck the tensor shapes, pixel conversion, thresholds and tests if replacing the model. Runtime and model attribution are in [dependency notices](ANDROID_DEPENDENCY_NOTICES.txt).
