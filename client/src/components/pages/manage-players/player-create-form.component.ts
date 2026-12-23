import { Component, computed, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ProfilePictureService } from '../../../services/profile-picture.service';
import { validatePlayerName, validateUsername } from '../../../utils/username-validation';
import { PlayerAvatarComponent } from '../../shared/player-avatar.component';

export interface PlayerCreateSubmit {
  username: string;
  displayName: string;
  contactInfo: string;
  profilePictureUrl: string | null;
}

@Component({
  selector: 'app-player-create-form',
  standalone: true,
  imports: [FormsModule, PlayerAvatarComponent],
  templateUrl: './player-create-form.component.html',
  styleUrl: './player-create-form.component.less'
})
export class PlayerCreateFormComponent {
  private readonly pictures = inject(ProfilePictureService);

  readonly submitted = output<PlayerCreateSubmit>();

  protected readonly username = signal('');
  protected readonly isUsernameValid = computed(() => validateUsername(this.username()).valid);
  protected readonly displayName = signal('');
  protected readonly contactInfo = signal('');
  protected readonly previewUrl = signal<string | null>(null);
  protected readonly pictureName = signal<string | null>(null);
  protected readonly fieldError = signal<string | null>(null);
  protected readonly isSaving = signal(false);
  protected readonly saveLabel = signal('Creating…');

  private selectedFile: File | null = null;
  private objectUrl: string | null = null;

  protected onFileChange(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    if (!file) {
      return;
    }

    const error = this.pictures.validateFile(file);
    if (error) {
      this.fieldError.set(error);
      input.value = '';
      return;
    }

    this.revokePreview();
    this.selectedFile = file;
    this.objectUrl = URL.createObjectURL(file);
    this.previewUrl.set(this.objectUrl);
    this.pictureName.set(file.name);
    this.fieldError.set(null);
  }

  protected clearPicture(fileInput: HTMLInputElement): void {
    this.selectedFile = null;
    this.pictureName.set(null);
    this.revokePreview();
    this.previewUrl.set(null);
    fileInput.value = '';
  }

  protected async submit(fileInput: HTMLInputElement): Promise<void> {
    if (this.isSaving()) return;

    const userCheck = validateUsername(this.username());
    if (!userCheck.valid) {
      this.fieldError.set(userCheck.error ?? 'Please enter a valid username.');
      return;
    }

    const rawDisplay = this.displayName().trim();
    const displayCheck = validatePlayerName(rawDisplay || userCheck.value);
    if (!displayCheck.valid) {
      this.fieldError.set(displayCheck.error ?? 'Please enter a valid display name.');
      return;
    }

    this.fieldError.set(null);
    this.isSaving.set(true);
    this.saveLabel.set(this.selectedFile ? 'Uploading picture…' : 'Creating…');

    try {
      // Picture is optional. Only hit HTTP upload when the user chose a file.
      let pictureUrl: string | null = null;
      if (this.selectedFile) {
        pictureUrl = await this.pictures.upload(this.selectedFile);
      }

      this.submitted.emit({
        username: userCheck.value,
        displayName: displayCheck.value,
        contactInfo: this.contactInfo().trim(),
        profilePictureUrl: pictureUrl
      });

      this.resetForm(fileInput);
    } catch (err) {
      this.fieldError.set(err instanceof Error ? err.message : 'Could not create player.');
    } finally {
      this.isSaving.set(false);
    }
  }

  private resetForm(fileInput: HTMLInputElement): void {
    this.username.set('');
    this.displayName.set('');
    this.contactInfo.set('');
    this.selectedFile = null;
    this.pictureName.set(null);
    this.revokePreview();
    this.previewUrl.set(null);
    this.fieldError.set(null);
    fileInput.value = '';
  }

  private revokePreview(): void {
    if (this.objectUrl) {
      URL.revokeObjectURL(this.objectUrl);
      this.objectUrl = null;
    }
  }
}
