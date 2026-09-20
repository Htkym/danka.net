# map-image-review revision 1

## Fixed scope

- Snapshot SHA-256: `4CFE314FA7F7216EE7E99D767418CC0C6E84FB87144548F9C921EE4629E4390D`
- Snapshot HEAD: `c67c7fd64297cd27649a486082769047d5f61718`
- All 12 target files matched their recorded SHA-256 before review.
- Relevant DI lines were inspected in `InfrastructureServices.cs:22,31` and `App.xaml.cs:19-23`; they were not added to the frozen source scope.

## Result

No confirmed High or Medium findings were found in the bounded review scope.

## Confirmed defenses

- `MapImageService.ImportAsync` validates permission, filename, operation ID, role, and the 64 MiB input bound before decode. It copies caller-owned bytes before its first await, so later caller mutation cannot change decoding, hashes, or stored source bytes.
- The codec accepts only decoder-reported PNG or JPEG. It validates both stored and EXIF-oriented dimensions against 16,384 pixels per side and 16 million pixels, requests BGRA8 pixels with EXIF orientation and sRGB color management, composites premultiplied alpha onto white, and feeds pixels to a new PNG encoder. Source metadata and hidden transparent RGB are not copied to the derived image.
- The original encrypted asset keeps the original filename, media type, un-oriented dimensions, and `PreservedInternal` policy. The derived descriptor is a separate `image/png`, links to the original through `DerivativeOfAssetId`, records the oriented dimensions and actual encrypted/plaintext hashes, and uses `ReencodedWithoutMetadata`.
- Both encrypted files are read back and verified before descriptors are added. A write, verification, or database failure leaves no descriptor, audit, or receipt committed. An original or derived encrypted object that reached its immutable final path can remain unreferenced, matching the explicit retention decision.
- The executor checks an existing receipt before invoking the callback that writes files. A committed same-operation retry returns the recorded result without assigning IDs or writing another file. Its digest binds actor, operation kind, filename, requested asset role, original SHA-256, and conversion profile; changed caller bytes fail with `OPERATION_MISMATCH`.
- Import links caller cancellation and the captured session lease before decode, checks cancellation after decode, and re-enters the standard executor lease/final-commit checks before file writes. Original and derived plaintext arrays are zeroed in `finally`, including decoder cancellation or ignored-cancellation returns.
- `ReadAsync` works without a codec. It permits only the derived internal/visitor PNG roles and validates descriptor policy and dimensions before decrypting. Asset storage validates envelope context, sizes, ciphertext hash, authenticated decryption, and plaintext hash. If cancellation, session invalidation, or another failure happens after the plaintext read, the service zeros the array before rethrowing; successful ownership is transferred through disposable `MapImageData`.
- `MapImageService` is registered independently in Infrastructure. The WinUI root registers `IMapImageCodec`, so production import does not take the optional-codec failure branch.

## Evidence and limitations

- `artifacts/fleet-mvp/map-image-service-test-2.log` reports two focused tests passed with zero warnings. The tests cover second-file failure rollback, intentional unreferenced encrypted original retention, successful retry plus receipt replay without writes, source-byte preservation, descriptor linkage/policy, caller mutation freezing, lock during an ignoring decoder, prevention of writes, and zeroing of copied input and decoded bytes.
- Per instruction, no build, test, restore, Git, or native launch was performed during this review.
- `MapImageCodec` has not been compiled or executed in the supplied evidence because the combined WinUI build is blocked elsewhere. The installed Windows SDK reference contains `OrientedPixelWidth`, `RespectExifOrientation`, and `ColorManageToSRgb`, but that read-only API-presence check does not replace compilation or pixel-level fixtures for EXIF rotation, ICC conversion, alpha compositing, and metadata absence.

