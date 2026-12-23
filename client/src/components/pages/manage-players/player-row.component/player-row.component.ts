import { DatePipe } from '@angular/common';
import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { PlayerListItem } from '../../../../generated/socket-message';
import { ProfilePictureService } from '../../../../services/profile-picture.service';
import { validatePlayerName } from '../../../../utils/username-validation';
import { PlayerAvatarComponent } from '../../../shared/player-avatar.component';

export interface PlayerDisplayNameSaveEvent {
  playerId: number;
  displayName: string;
  contactInfo: string;
  profilePictureUrl: string | null;
}

@Component({
  selector: 'tr[app-player-row]',
  standalone: true,
  imports: [FormsModule, DatePipe, PlayerAvatarComponent],
  templateUrl: './player-row.component.html',
  styleUrl: './player-row.component.less'
})
export class PlayerRowComponent {
  private readonly pictures = inject(ProfilePictureService);

  readonly item = input.required<PlayerListItem>();
  readonly savePlayer = output<PlayerDisplayNameSaveEvent>();
  readonly cancelEdit = output<number>();
  readonly toggleStatus = output<PlayerListItem>();
  readonly isInactiveView = input(false);

  protected readonly isEditing = signal(false);
  protected readonly isSaving = signal(false);
  protected readonly draftDisplayName = signal('');
  protected readonly draftContactInfo = signal('');
  protected readonly draftPictureUrl = signal<string | null>(null);
  protected readonly draftPreviewUrl = signal<string | null>(null);
  protected readonly editError = signal<string | null>(null);

  private draftFile: File | null = null;
  private objectUrl: string | null = null;

  constructor() {
    effect(() => {
      const row = this.item();
      if (!this.isEditing()) {
        this.resetDraftFromItem(row);
      }
    });
  }

  protected enterEdit(): void {
    this.resetDraftFromItem(this.item());
    this.isEditing.set(true);
  }

  protected onCancel(): void {
    this.resetDraftFromItem(this.item());
    this.isEditing.set(false);
    this.cancelEdit.emit(this.item().player.id);
  }

  protected onFileChange(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    if (!file) {
      return;
    }

    const error = this.pictures.validateFile(file);
    if (error) {
      this.editError.set(error);
      input.value = '';
      return;
    }

    this.revokePreview();
    this.draftFile = file;
    this.objectUrl = URL.createObjectURL(file);
    this.draftPreviewUrl.set(this.objectUrl);
    this.editError.set(null);
  }

  protected clearPicture(fileInput?: HTMLInputElement): void {
    this.draftFile = null;
    this.draftPictureUrl.set(null);
    this.revokePreview();
    this.draftPreviewUrl.set(null);
    if (fileInput) {
      fileInput.value = '';
    }
  }

  protected async onSave(): Promise<void> {
    const row = this.item();
    const check = validatePlayerName(this.draftDisplayName());
    if (!check.valid) {
      this.editError.set(check.error ?? 'Invalid display name.');
      return;
    }

    this.editError.set(null);
    this.isSaving.set(true);

    try {
      let pictureUrl = this.draftPictureUrl();
      if (this.draftFile) {
        pictureUrl = await this.pictures.upload(this.draftFile);
      }

      this.savePlayer.emit({
        playerId: row.player.id,
        displayName: check.value,
        contactInfo: this.draftContactInfo().trim(),
        profilePictureUrl: pictureUrl
      });
      this.isEditing.set(false);
    } catch (err) {
      this.editError.set(err instanceof Error ? err.message : 'Could not save player.');
    } finally {
      this.isSaving.set(false);
    }
  }

  private resetDraftFromItem(row: PlayerListItem): void {
    this.draftDisplayName.set(row.player.displayName);
    this.draftContactInfo.set(row.player.contactInfo ?? '');
    this.draftPictureUrl.set(row.player.profilePictureUrl);
    this.draftFile = null;
    this.revokePreview();
    this.draftPreviewUrl.set(row.player.profilePictureUrl);
    this.editError.set(null);
    this.isSaving.set(false);
  }

  private revokePreview(): void {
    if (this.objectUrl) {
      URL.revokeObjectURL(this.objectUrl);
      this.objectUrl = null;
    }
  }
}
