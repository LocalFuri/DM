BACKUPS OF FILES CHANGED BY CLAUDE

Before Claude changes a file in the project, it first saves an unchanged copy here:

  Backups\<date>_<time>_<short topic>\<file name>

Each folder also gets a CHANGES.txt: what was changed, in which method, and how to test it.

To undo a change: copy the file from the backup folder back to its place
(for example Assets\Editor\ViewportLayoutEditor.Magic.cs) and let Unity recompile.

Backups are kept until you delete them. This folder is outside Assets, so Unity ignores it.
