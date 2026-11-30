# Legal Notice

## Disclaimer

VIDEOit is provided **“as is”**, without warranty of any kind, express or implied, including but not limited to the warranties of merchantability and fitness for a particular purpose (see sections 15 and 16 of the GNU General Public License v3 in [LICENSE.md](LICENSE.md)).

To the extent permitted by applicable law, the author is not liable for any damages arising from the use of VIDEOit, including data loss, overwritten or deleted files, or interrupted operation. Mandatory statutory liability (e.g. for intent or gross negligence, fraudulently concealed defects, or under product liability law) remains unaffected.

## Files

- **Overwrite original** (trimming) replaces the file with the trimmed version after a confirmation (which can be switched off). No backup is made; the removed parts are gone. *Save copy* (default) never touches the original.
- *Fast* trimming copies the streams and cuts at keyframes – a part may start earlier than the chosen cut. *Frame exact* re-encodes the video (H.264 – graphics card or x264) and audio (AAC); quality and size can differ from the original. Embedded subtitles are not taken over.
- Still frames and trimmed copies are written as new files; existing files are never overwritten by a copy.

## Codecs and patents

Decoding is done by libmpv/FFmpeg (GPL builds) and the hardware decoders of Windows; frame exact export encodes H.264 with the graphics card or x264. Some video and audio formats may be subject to patents in some countries; the operator is responsible for the lawful use of the formats played.

## Operator responsibility

The operator is responsible for:

- the files opened with VIDEOit and the rights to their content,
- deployment, policies and default settings on multi-user systems (terminal servers) and informing their users,
- compliance with company policies and applicable data protection law.

## Contact

sksdesign | complicatiion · legal notice (Impressum) and contact: [sksdesign.de](https://sksdesign.de)
